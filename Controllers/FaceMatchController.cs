using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;

namespace PoliceBackend.Controllers;

// Nhan dien khuon mat truy na bang Face++:
// camera (bam Enter tren laptop) chup anh -> POST /api/wanted/face-match
// -> Face++ tim mat trong anh -> so voi anh cua tung doi tuong truy na
// -> giong tren nguong: luu anh, tao tin bao "face" cho Ho tro / Admin xac nhan.
// Khong giong: anh KHONG duoc luu (chi tra ket qua).
public static class FaceMatchController
{
    private const int MaxPhotoBytes = 4 * 1024 * 1024;
    private static readonly ConcurrentDictionary<string, DateTimeOffset> LastCallBySource = new(StringComparer.Ordinal);

    public static async Task<IResult> MatchAsync(
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        AuthService authService,
        FacePlusPlusService facePlusPlus,
        IHubContext<IncidentHub> hubContext,
        IHttpClientFactory httpClientFactory,
        CancellationToken ct)
    {
        // Nguoi goi: thiet bi IoT (khoa X-Device-Key) hoac tai khoan Admin / Ho tro.
        IotDeviceRecord? device = null;
        string sourceName;
        if (context.Request.Headers.ContainsKey(IotController.DeviceKeyHeader))
        {
            var (found, denied) = await IotController.FindDeviceAsync(context, dbContext, ct);
            if (found is null) return denied!;
            device = found;
            device.LastSeenAt = DateTimeOffset.UtcNow;
            sourceName = $"Camera {device.Name}";
        }
        else if (context.User.IsInRole(AppRoles.Admin) || context.User.IsInRole(AppRoles.Support))
        {
            sourceName = authService.GetActorSnapshot(context.User).DisplayName;
        }
        else
        {
            return Results.Json(new { message = "Cần khóa thiết bị camera hoặc tài khoản Admin / Hỗ trợ." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var sourceKey = device is null ? "user:" + context.User.Identity?.Name : "device:" + device.Id;
        var now = DateTimeOffset.UtcNow;
        if (LastCallBySource.TryGetValue(sourceKey, out var last) && now - last < TimeSpan.FromSeconds(2))
            return Results.Json(new { message = "Chụp quá nhanh, chờ 2 giây." }, statusCode: StatusCodes.Status429TooManyRequests);
        LastCallBySource[sourceKey] = now;

        var (image, readError, form) = await ReadImageAsync(context, ct);
        if (image is null) return Results.BadRequest(new { message = readError });

        if (!facePlusPlus.IsConfigured)
            return Results.Json(new { status = "not_configured", message = "Máy chủ chưa có khóa Face++." }, statusCode: StatusCodes.Status503ServiceUnavailable);

        var wanted = await dbContext.WantedPersons.AsNoTracking()
            .Where(item => item.IsActive && item.PhotoUrl != null && item.PhotoUrl != "")
            .ToListAsync(ct);
        if (wanted.Count == 0)
            return Results.Ok(new { status = "no_wanted_photos", message = "Chưa có đối tượng truy nã nào có ảnh khuôn mặt." });

        try
        {
            var detected = await facePlusPlus.DetectAsync(image, ct);
            if (detected.Faces.Count == 0)
            {
                await dbContext.SaveChangesAsync(ct);
                return Results.Ok(new { status = "no_face", faceCount = 0, message = "Không thấy khuôn mặt trong ảnh. Đứng gần hơn, nhìn thẳng camera, đủ sáng." });
            }

            var face = detected.Faces[0];
            var candidates = new List<FaceCandidate>();
            var skipped = new List<string>();
            foreach (var person in wanted)
            {
                var cacheKey = $"{person.Id:N}|{person.PhotoUrl}";
                string? token;
                try
                {
                    token = await facePlusPlus.GetReferenceTokenAsync(cacheKey,
                        () => LoadPhotoAsync(person.PhotoUrl!, environment, dbContext, httpClientFactory, ct), ct);
                }
                catch (FacePlusPlusException error) when (error.Code is "bad_image")
                {
                    token = null;
                }
                if (token is null) { skipped.Add(person.FullName); continue; }

                FaceCompareResult result;
                try
                {
                    result = await facePlusPlus.CompareTokensAsync(face.Token, token, ct);
                }
                catch (FacePlusPlusException error) when (error.Code == "invalid_face_token")
                {
                    FacePlusPlusService.ForgetReference($"{person.Id:N}|");
                    token = await facePlusPlus.GetReferenceTokenAsync(cacheKey,
                        () => LoadPhotoAsync(person.PhotoUrl!, environment, dbContext, httpClientFactory, ct), ct);
                    if (token is null) { skipped.Add(person.FullName); continue; }
                    result = await facePlusPlus.CompareTokensAsync(face.Token, token, ct);
                }
                candidates.Add(new FaceCandidate(person.Id, person.FullName, person.Crime, person.DangerLevel,
                    IncidentPhotoAccess.Sign(person.PhotoUrl!), result.Confidence, result.Threshold, result.Confidence >= result.Threshold));
            }

            var ranked = candidates.OrderByDescending(item => item.Confidence).ToList();
            var best = ranked.FirstOrDefault();
            if (best is null || !best.IsMatch)
            {
                await dbContext.SaveChangesAsync(ct);
                return Results.Ok(new
                {
                    status = "no_match",
                    faceCount = detected.Faces.Count,
                    faceSize = $"{face.Width}x{face.Height}",
                    best,
                    candidates = ranked.Take(5),
                    skipped,
                    message = "Không trùng ai trong danh sách truy nã. Ảnh không được lưu.",
                });
            }

            // Trung khop: can vi tri (camera da dang ky vi tri, hoac nguoi gui kem GPS) de dua len ban do truy bat.
            double lat = 0, lng = 0;
            double? accuracy = null;
            var locationSource = "";
            if (TryLocation(context, form, out var givenLat, out var givenLng, out var givenAccuracy))
            {
                (lat, lng, accuracy) = (givenLat, givenLng, givenAccuracy);
                locationSource = "vị trí thật lúc chụp (máy gửi kèm" + (accuracy is double a ? $", sai số khoảng {a:0} m)" : ")");
            }
            else if (device is not null && (device.Latitude != 0 || device.Longitude != 0))
            {
                (lat, lng) = (device.Latitude, device.Longitude);
                locationSource = "vị trí khai báo của camera (máy không gửi kèm vị trí)";
            }
            var hasLocation = locationSource.Length > 0;
            var confidenceText = best.Confidence.ToString("0.#", CultureInfo.InvariantCulture);
            if (!hasLocation)
            {
                await dbContext.SaveChangesAsync(ct);
                return Results.Ok(new
                {
                    status = "match",
                    faceCount = detected.Faces.Count,
                    faceSize = $"{face.Width}x{face.Height}",
                    best,
                    candidates = ranked.Take(5),
                    skipped,
                    sightingId = (Guid?)null,
                    message = $"Nghi trùng {best.FullName} ({confidenceText}%). Ảnh gửi không kèm vị trí nên chỉ hiện kết quả, không tạo tin báo và không lưu ảnh.",
                });
            }

            // Cung nguoi gui, cung doi tuong trong 60 giay: khong tao them tin trung lap.
            var reporter = device is null ? Trim(authService.GetActorSnapshot(context.User).Username, 160) : $"iot:{device.Id:N}";
            var recentSince = now.AddSeconds(-60);
            var recent = await dbContext.PursuitSightings.AsNoTracking()
                .Where(item => item.Mode == "face" && item.WantedPersonId == best.WantedPersonId
                    && item.ReporterUsername == reporter && item.CreatedAt > recentSince)
                .OrderByDescending(item => item.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (recent is not null)
            {
                await dbContext.SaveChangesAsync(ct);
                return Results.Ok(new
                {
                    status = "match",
                    faceCount = detected.Faces.Count,
                    faceSize = $"{face.Width}x{face.Height}",
                    best,
                    candidates = ranked.Take(5),
                    skipped,
                    sightingId = recent.Id,
                    message = $"Nghi trùng {best.FullName} ({confidenceText}%). Đã báo Hỗ trợ / Admin lúc nãy, không gửi lặp lại.",
                });
            }

            // Luu anh lam bang chung va tao tin bao cho Ho tro / Admin xac nhan.
            var fileName = $"{Guid.NewGuid():N}{IncidentPhotoMetadata.GetExtension(image) ?? ".jpg"}";
            var photoUrl = $"/uploads/{fileName}";
            dbContext.StoredUploads.Add(new StoredUploadRecord
            {
                FileName = fileName, ContentType = StoredUploadFiles.ContentTypeFor(fileName), Bytes = image, CreatedAt = now,
            });
            try
            {
                var uploadRoot = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads");
                Directory.CreateDirectory(uploadRoot);
                await File.WriteAllBytesAsync(Path.Combine(uploadRoot, fileName), image, ct);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Van con ban sao trong database.
            }

            var activeCase = await dbContext.PursuitCases.AsNoTracking()
                .Where(item => item.WantedPersonId == best.WantedPersonId && item.Status == PursuitStatuses.Active)
                .OrderByDescending(item => item.CreatedAt)
                .FirstOrDefaultAsync(ct);

            var sighting = new PursuitSightingRecord
            {
                Id = Guid.NewGuid(),
                CaseId = activeCase?.Id,
                WantedPersonId = best.WantedPersonId,
                ReporterUsername = reporter,
                ReporterName = Trim(sourceName, 160),
                Latitude = lat,
                Longitude = lng,
                AccuracyMeters = accuracy,
                Direction = string.Empty,
                Note = Trim($"Nhận diện khuôn mặt (Face++): giống {best.FullName} {confidenceText}% (ngưỡng {best.Threshold:0.#}%). "
                    + $"Lấy {locationSource}. "
                    + (device is null || string.IsNullOrWhiteSpace(device.Address) ? "" : $"Camera: {device.Name} ({device.Address}). ")
                    + "Máy chỉ gợi ý, cần cán bộ xác nhận.", 1000),
                PhotoUrl = photoUrl,
                Mode = "face",
                CreatedAt = now,
            };
            dbContext.PursuitSightings.Add(sighting);
            await dbContext.SaveChangesAsync(ct);

            await hubContext.Clients.Groups("support-reports", "incident-staff")
                .SendAsync("PursuitSightingCreated", new { sighting.Id, sighting.CaseId, sighting.Mode }, ct);
            await hubContext.Clients.Groups("support-reports", "incident-staff")
                .SendAsync("FaceMatchDetected", new
                {
                    sightingId = sighting.Id,
                    best.WantedPersonId,
                    best.FullName,
                    best.Confidence,
                    source = sourceName,
                    photoUrl = IncidentPhotoAccess.Sign(photoUrl),
                    best.PhotoUrl,
                    createdAt = now,
                }, ct);

            return Results.Ok(new
            {
                status = "match",
                faceCount = detected.Faces.Count,
                faceSize = $"{face.Width}x{face.Height}",
                best,
                candidates = ranked.Take(5),
                skipped,
                sightingId = sighting.Id,
                capturePhotoUrl = IncidentPhotoAccess.Sign(photoUrl),
                message = $"Nghi trùng {best.FullName} ({confidenceText}%). Đã báo Hỗ trợ / Admin xác nhận.",
            });
        }
        catch (FacePlusPlusException error)
        {
            var code = error.Code is "authentication_failed" or "not_configured" ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status502BadGateway;
            return Results.Json(new { status = "face_api_error", code = error.Code, message = error.Message }, statusCode: code);
        }
    }

    // Ho tro / Admin tai anh khuon mat cho doi tuong truy na.
    public static async Task<IResult> UploadWantedPhotoAsync(
        Guid id,
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        FacePlusPlusService facePlusPlus,
        CancellationToken ct)
    {
        var record = await dbContext.WantedPersons.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy đối tượng." });

        var (image, readError, _) = await ReadImageAsync(context, ct);
        if (image is null) return Results.BadRequest(new { message = readError });

        int? faceCount = null;
        string? faceWarning = null;
        if (facePlusPlus.IsConfigured)
        {
            try
            {
                var detected = await facePlusPlus.DetectAsync(image, ct);
                faceCount = detected.Faces.Count;
                if (faceCount == 0)
                    return Results.BadRequest(new { message = "Face++ không thấy khuôn mặt trong ảnh này. Chọn ảnh rõ mặt, nhìn thẳng." });
                if (faceCount > 1) faceWarning = "Ảnh có nhiều khuôn mặt, máy sẽ dùng mặt to nhất.";
            }
            catch (FacePlusPlusException error)
            {
                faceWarning = $"Chưa kiểm tra được khuôn mặt: {error.Message}";
            }
        }

        var fileName = $"{Guid.NewGuid():N}{IncidentPhotoMetadata.GetExtension(image) ?? ".jpg"}";
        dbContext.StoredUploads.Add(new StoredUploadRecord
        {
            FileName = fileName, ContentType = StoredUploadFiles.ContentTypeFor(fileName), Bytes = image, CreatedAt = DateTimeOffset.UtcNow,
        });
        try
        {
            var uploadRoot = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads");
            Directory.CreateDirectory(uploadRoot);
            await File.WriteAllBytesAsync(Path.Combine(uploadRoot, fileName), image, ct);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        record.PhotoUrl = $"/uploads/{fileName}";
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        FacePlusPlusService.ForgetReference($"{record.Id:N}|");

        return Results.Ok(new { wanted = PursuitController.WithSignedPhoto(record), faceCount, faceWarning });
    }

    public static IResult GetStatus(FacePlusPlusService facePlusPlus) =>
        Results.Ok(new { configured = facePlusPlus.IsConfigured, threshold = facePlusPlus.ConfiguredThreshold });

    private static async Task<(byte[]? Image, string? Error, IFormCollection? Form)> ReadImageAsync(HttpContext context, CancellationToken ct)
    {
        byte[] bytes;
        IFormCollection? form = null;
        if (context.Request.HasFormContentType)
        {
            form = await context.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("photo") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return (null, "Cần gửi ảnh (trường photo).", form);
            if (file.Length > MaxPhotoBytes) return (null, "Ảnh quá lớn (tối đa 4MB).", form);
            using var stream = new MemoryStream((int)file.Length);
            await file.CopyToAsync(stream, ct);
            bytes = stream.ToArray();
        }
        else
        {
            using var stream = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await context.Request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (stream.Length + read > MaxPhotoBytes) return (null, "Ảnh quá lớn (tối đa 4MB).", null);
                stream.Write(buffer, 0, read);
            }
            bytes = stream.ToArray();
        }
        if (bytes.Length == 0) return (null, "Cần gửi ảnh JPEG hoặc PNG.", form);
        var extension = IncidentPhotoMetadata.GetExtension(bytes);
        if (extension is not (".jpg" or ".png")) return (null, "Chỉ nhận ảnh JPEG hoặc PNG.", form);
        return (bytes, null, form);
    }

    private static async Task<byte[]?> LoadPhotoAsync(
        string photoUrl, IWebHostEnvironment environment, IncidentDbContext dbContext, IHttpClientFactory httpClientFactory, CancellationToken ct)
    {
        if (photoUrl.StartsWith("/uploads/", StringComparison.Ordinal))
        {
            var fileName = Path.GetFileName(photoUrl.Split('?')[0]);
            var path = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads", fileName);
            if (File.Exists(path)) return await File.ReadAllBytesAsync(path, ct);
            var stored = await dbContext.StoredUploads.AsNoTracking().FirstOrDefaultAsync(item => item.FileName == fileName, ct);
            return stored?.Bytes;
        }
        if (!photoUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var client = httpClientFactory.CreateClient("wanted-photo");
            client.Timeout = TimeSpan.FromSeconds(10);
            using var response = await client.GetAsync(photoUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength is > MaxPhotoBytes) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length is > 0 and <= MaxPhotoBytes ? bytes : null;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    // Vi tri gui kem: truong form (multipart) hoac tham so ?latitude=&longitude=&accuracy= (khi gui anh tho).
    private static bool TryLocation(HttpContext context, IFormCollection? form, out double lat, out double lng, out double? accuracy)
    {
        accuracy = null;
        var query = context.Request.Query;
        var latText = form?["latitude"].ToString() is { Length: > 0 } fl ? fl : query["latitude"].ToString();
        var lngText = form?["longitude"].ToString() is { Length: > 0 } fg ? fg : query["longitude"].ToString();
        var accText = form?["accuracy"].ToString() is { Length: > 0 } fa ? fa : query["accuracy"].ToString();
        lng = 0;
        if (!TryDouble(latText, out lat) || !TryDouble(lngText, out lng)) return false;
        if (lat is < -90 or > 90 || lng is < -180 or > 180 || (lat == 0 && lng == 0)) return false;
        if (TryDouble(accText, out var acc) && acc is > 0 and < 100000) accuracy = Math.Round(acc);
        return true;
    }

    private static bool TryDouble(Microsoft.Extensions.Primitives.StringValues value, out double result) =>
        double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out result) && double.IsFinite(result);

    private static string Trim(string value, int max) => value.Length > max ? value[..max] : value;
}

public sealed record FaceCandidate(
    Guid WantedPersonId, string FullName, string Crime, string DangerLevel, string PhotoUrl,
    double Confidence, double Threshold, bool IsMatch);
