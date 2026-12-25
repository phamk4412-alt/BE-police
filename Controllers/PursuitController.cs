using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;

namespace PoliceBackend.Controllers;

// Luong truy bat nhanh:
// nguoi dan thay doi tuong -> chup anh / bam theo (anh + GPS + huong) gui len
// -> Ho tro / Admin xac nhan tin -> diem da xac nhan noi thanh duong chay tren ban do
// -> Admin dieu phoi don vi canh sat gan nhat toi diem chan -> canh sat nhan lenh tren app.
public static class PursuitController
{
    private const int MaxPhotoBytes = 4 * 1024 * 1024;
    private static readonly ConcurrentDictionary<string, DateTimeOffset> LastSightingByUser = new(StringComparer.OrdinalIgnoreCase);

    // ---------- Truy na (cong khai) ----------

    public static async Task<IResult> GetWantedAsync(string? q, IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        var items = await dbContext.WantedPersons.AsNoTracking().Where(item => item.IsActive).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = Fold(q);
            items = items.Where(item => Fold($"{item.FullName} {item.Alias} {item.Crime} {item.LastKnownArea} {item.Features}").Contains(term)).ToList();
        }
        return Results.Ok(items.OrderByDescending(item => DangerRank(item.DangerLevel)).ThenByDescending(item => item.UpdatedAt).Select(WithSignedPhoto));
    }

    public static async Task<IResult> GetAllWantedAsync(IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        var items = await dbContext.WantedPersons.AsNoTracking().OrderByDescending(item => item.UpdatedAt).ToListAsync(ct);
        return Results.Ok(items.Select(WithSignedPhoto));
    }

    public static async Task<IResult> CreateWantedAsync(WantedPersonRequest request, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = new WantedPersonRecord { Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow };
        var error = ApplyWanted(record, request);
        if (error is not null) return Results.BadRequest(new { message = error });
        dbContext.WantedPersons.Add(record);
        await dbContext.SaveChangesAsync(ct);
        return Results.Ok(WithSignedPhoto(record));
    }

    public static async Task<IResult> UpdateWantedAsync(Guid id, WantedPersonRequest request, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = await dbContext.WantedPersons.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy đối tượng." });
        var error = ApplyWanted(record, request);
        if (error is not null) return Results.BadRequest(new { message = error });
        await dbContext.SaveChangesAsync(ct);
        FacePlusPlusService.ForgetReference($"{record.Id:N}|");
        return Results.Ok(WithSignedPhoto(record));
    }

    public static async Task<IResult> DeleteWantedAsync(Guid id, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = await dbContext.WantedPersons.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy đối tượng." });
        dbContext.WantedPersons.Remove(record);
        await dbContext.SaveChangesAsync(ct);
        FacePlusPlusService.ForgetReference($"{record.Id:N}|");
        return Results.NoContent();
    }

    // Anh truy na tai len nam o /uploads (can chu ky de xem); link ngoai giu nguyen.
    public static WantedPersonRecord WithSignedPhoto(WantedPersonRecord item) => new()
    {
        Id = item.Id, FullName = item.FullName, Alias = item.Alias, BirthYear = item.BirthYear, Gender = item.Gender,
        Crime = item.Crime, DangerLevel = item.DangerLevel, Features = item.Features, LastKnownArea = item.LastKnownArea,
        PhotoUrl = item.PhotoUrl is null ? null : IncidentPhotoAccess.Sign(item.PhotoUrl),
        SourceNote = item.SourceNote, IsSample = item.IsSample, IsActive = item.IsActive,
        CreatedAt = item.CreatedAt, UpdatedAt = item.UpdatedAt,
    };

    private static string? ApplyWanted(WantedPersonRecord record, WantedPersonRequest request)
    {
        var name = Clean(request.FullName, 160);
        if (name.Length == 0) return "Cần nhập họ tên.";
        var danger = string.IsNullOrWhiteSpace(request.DangerLevel) ? "thuong" : request.DangerLevel.Trim();
        if (!PursuitStatuses.IsDangerLevel(danger)) return "Mức độ phải là thuong, nguy_hiem hoặc dac_biet.";
        var photo = Clean(request.PhotoUrl, 1000);
        // Anh tai len may chu tra ve link co chu ky (?expires=...), chi luu phan duong dan.
        if (photo.StartsWith("/uploads/", StringComparison.Ordinal)) photo = photo.Split('?')[0];
        else if (photo.Length > 0 && !photo.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "Link ảnh phải bắt đầu bằng https:// (hoặc tải ảnh lên).";
        if (request.BirthYear is < 1900 or > 2025) return "Năm sinh không hợp lệ.";
        record.FullName = name;
        record.Alias = Clean(request.Alias, 160);
        record.BirthYear = request.BirthYear;
        record.Gender = Clean(request.Gender, 16);
        record.Crime = Clean(request.Crime, 500);
        record.DangerLevel = danger;
        record.Features = Clean(request.Features, 1000);
        record.LastKnownArea = Clean(request.LastKnownArea, 300);
        record.PhotoUrl = photo.Length == 0 ? null : photo;
        record.SourceNote = Clean(request.SourceNote, 500);
        record.IsSample = request.IsSample ?? false;
        record.IsActive = request.IsActive ?? true;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        return null;
    }

    // ---------- Camera giao thong ----------

    public static async Task<IResult> GetCamerasAsync(IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        return Results.Ok(await dbContext.TrafficCameras.AsNoTracking().Where(item => item.IsActive).OrderBy(item => item.Name).ToListAsync(ct));
    }

    public static async Task<IResult> GetAllCamerasAsync(IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        return Results.Ok(await dbContext.TrafficCameras.AsNoTracking().OrderBy(item => item.Name).ToListAsync(ct));
    }

    public static async Task<IResult> CreateCameraAsync(TrafficCameraRequest request, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = new TrafficCameraRecord { Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow };
        var error = ApplyCamera(record, request);
        if (error is not null) return Results.BadRequest(new { message = error });
        dbContext.TrafficCameras.Add(record);
        await dbContext.SaveChangesAsync(ct);
        return Results.Ok(record);
    }

    public static async Task<IResult> UpdateCameraAsync(Guid id, TrafficCameraRequest request, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = await dbContext.TrafficCameras.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy camera." });
        var error = ApplyCamera(record, request);
        if (error is not null) return Results.BadRequest(new { message = error });
        await dbContext.SaveChangesAsync(ct);
        return Results.Ok(record);
    }

    public static async Task<IResult> DeleteCameraAsync(Guid id, IncidentDbContext dbContext, CancellationToken ct)
    {
        var record = await dbContext.TrafficCameras.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy camera." });
        dbContext.TrafficCameras.Remove(record);
        await dbContext.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static string? ApplyCamera(TrafficCameraRecord record, TrafficCameraRequest request)
    {
        var name = Clean(request.Name, 160);
        if (name.Length == 0) return "Cần nhập tên camera.";
        if (!ValidCoordinate(request.Latitude, request.Longitude)) return "Tọa độ không hợp lệ.";
        var snapshot = Clean(request.SnapshotUrl, 1000);
        var page = Clean(request.PageUrl, 1000);
        if (snapshot.Length > 0 && !IsHttpUrl(snapshot)) return "Link ảnh camera phải là http(s)://";
        if (page.Length > 0 && !IsHttpUrl(page)) return "Link trang camera phải là http(s)://";
        record.Name = name;
        record.Latitude = request.Latitude;
        record.Longitude = request.Longitude;
        record.SnapshotUrl = snapshot.Length == 0 ? null : snapshot;
        record.PageUrl = page.Length == 0 ? null : page;
        record.RefreshSeconds = Math.Clamp(request.RefreshSeconds ?? 10, 2, 300);
        record.Source = Clean(request.Source, 300);
        record.IsActive = request.IsActive ?? true;
        return null;
    }

    // ---------- Nguoi dan bao nhin thay ----------

    public static async Task<IResult> CreateSightingAsync(
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        AuthService authService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken ct)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var now = DateTimeOffset.UtcNow;
        if (LastSightingByUser.TryGetValue(actor.Username, out var last) && now - last < TimeSpan.FromSeconds(3))
            return Results.Json(new { message = "Gửi quá nhanh, chờ vài giây." }, statusCode: StatusCodes.Status429TooManyRequests);

        var form = await context.Request.ReadFormAsync(ct);
        if (!TryDouble(form["latitude"], out var lat) || !TryDouble(form["longitude"], out var lng) || !ValidCoordinate(lat, lng))
            return Results.BadRequest(new { message = "Cần vị trí GPS hợp lệ." });

        double? heading = TryDouble(form["heading"], out var h) && h is >= 0 and <= 360 ? h : null;
        double? accuracy = TryDouble(form["accuracy"], out var a) && a is >= 0 and < 100000 ? a : null;
        Guid? caseId = Guid.TryParse(form["caseId"], out var c) ? c : null;
        Guid? wantedId = Guid.TryParse(form["wantedPersonId"], out var w) ? w : null;
        if (caseId is Guid cid && !await dbContext.PursuitCases.AnyAsync(item => item.Id == cid && item.Status == PursuitStatuses.Active, ct))
            caseId = null;

        string? photoUrl = null;
        byte[]? bytes = null;
        string? fileName = null;
        var photo = form.Files.GetFile("photo");
        if (photo is not null && photo.Length > 0)
        {
            if (photo.Length > MaxPhotoBytes) return Results.BadRequest(new { message = "Ảnh quá lớn (tối đa 4MB)." });
            using var stream = new MemoryStream((int)photo.Length);
            await photo.CopyToAsync(stream, ct);
            bytes = stream.ToArray();
            var extension = IncidentPhotoMetadata.GetExtension(bytes);
            if (extension is null) return Results.BadRequest(new { message = "Ảnh không hợp lệ." });
            fileName = $"{Guid.NewGuid():N}{extension}";
            photoUrl = $"/uploads/{fileName}";
        }

        var mode = form["mode"].ToString() == "follow" ? "follow" : "photo";
        var record = new PursuitSightingRecord
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            WantedPersonId = wantedId,
            ReporterUsername = Clean(actor.Username, 160),
            ReporterName = Clean(actor.DisplayName, 160),
            Latitude = lat,
            Longitude = lng,
            AccuracyMeters = accuracy,
            HeadingDegrees = heading,
            Direction = Clean(form["direction"], 120),
            Note = Clean(form["note"], 1000),
            PhotoUrl = photoUrl,
            Mode = mode,
            CreatedAt = now,
        };

        if (bytes is not null && fileName is not null)
        {
            var uploadRoot = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads");
            Directory.CreateDirectory(uploadRoot);
            await File.WriteAllBytesAsync(Path.Combine(uploadRoot, fileName), bytes, ct);
        }

        dbContext.PursuitSightings.Add(record);
        await dbContext.SaveChangesAsync(ct);
        LastSightingByUser[actor.Username] = now;

        await hubContext.Clients.Groups("support-reports", "incident-staff")
            .SendAsync("PursuitSightingCreated", new { record.Id, record.CaseId, record.Mode }, ct);
        return Results.Ok(new { message = "Đã gửi. Cán bộ sẽ xác minh trước khi dùng thông tin này.", sighting = ToResponse(record) });
    }

    public static async Task<IResult> GetMySightingsAsync(HttpContext context, AuthService authService, IncidentDbContext dbContext, CancellationToken ct)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var items = await dbContext.PursuitSightings.AsNoTracking()
            .Where(item => item.ReporterUsername == actor.Username)
            .OrderByDescending(item => item.CreatedAt).Take(30).ToListAsync(ct);
        return Results.Ok(items.Select(ToResponse));
    }

    // ---------- Can bo: xac minh, vu truy bat, dieu phoi ----------

    public static async Task<IResult> GetSightingsAsync(string? status, IncidentDbContext dbContext, CancellationToken ct)
    {
        var query = dbContext.PursuitSightings.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(item => item.Status == status);
        var items = await query.OrderByDescending(item => item.CreatedAt).Take(200).ToListAsync(ct);
        return Results.Ok(items.Select(ToResponse));
    }

    public static async Task<IResult> ReviewSightingAsync(
        Guid id, SightingReviewRequest request, HttpContext context, AuthService authService,
        IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        if (request.Status is not (PursuitStatuses.SightingConfirmed or PursuitStatuses.SightingRejected or PursuitStatuses.SightingPending))
            return Results.BadRequest(new { message = "Trạng thái phải là confirmed, rejected hoặc pending." });
        var sighting = await dbContext.PursuitSightings.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (sighting is null) return Results.NotFound(new { message = "Không tìm thấy tin báo." });

        if (request.CaseId is Guid caseId)
        {
            if (!await dbContext.PursuitCases.AnyAsync(item => item.Id == caseId, ct))
                return Results.BadRequest(new { message = "Vụ truy bắt không tồn tại." });
            sighting.CaseId = caseId;
        }
        if (request.Status == PursuitStatuses.SightingConfirmed && sighting.CaseId is null)
            return Results.BadRequest(new { message = "Chọn vụ truy bắt để gắn tin này trước khi xác nhận." });

        var actor = authService.GetActorSnapshot(context.User);
        sighting.Status = request.Status;
        sighting.ReviewedBy = Clean(actor.DisplayName, 160);
        sighting.ReviewedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        if (sighting.CaseId is Guid touched) await RefreshCaseLastPointAsync(dbContext, touched, ct);

        await hubContext.Clients.Groups("support-reports", "incident-staff")
            .SendAsync("PursuitChanged", new { sighting.CaseId }, ct);
        return Results.Ok(ToResponse(sighting));
    }

    public static async Task<IResult> GetCasesAsync(bool? all, IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        var cases = await dbContext.PursuitCases.AsNoTracking()
            .Where(item => all == true || item.Status == PursuitStatuses.Active)
            .OrderByDescending(item => item.CreatedAt).Take(50).ToListAsync(ct);
        return Results.Ok(await BuildCaseResponsesAsync(dbContext, cases, ct));
    }

    public static async Task<IResult> CreateCaseAsync(
        PursuitCaseRequest request, HttpContext context, AuthService authService,
        IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        WantedPersonRecord? wanted = null;
        if (request.WantedPersonId is Guid wid)
        {
            wanted = await dbContext.WantedPersons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == wid, ct);
            if (wanted is null) return Results.BadRequest(new { message = "Đối tượng truy nã không tồn tại." });
        }
        var title = Clean(request.Title, 200);
        if (title.Length == 0) title = wanted is null ? "" : $"Truy bắt {wanted.FullName}";
        if (title.Length == 0) return Results.BadRequest(new { message = "Cần nhập tên vụ truy bắt." });

        var actor = authService.GetActorSnapshot(context.User);
        var record = new PursuitCaseRecord
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = Clean(request.Description, 2000),
            WantedPersonId = wanted?.Id,
            CreatedBy = Clean(actor.DisplayName, 160),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        dbContext.PursuitCases.Add(record);
        await dbContext.SaveChangesAsync(ct);
        await hubContext.Clients.Groups("support-reports", "incident-staff").SendAsync("PursuitChanged", new { CaseId = record.Id }, ct);
        return Results.Ok((await BuildCaseResponsesAsync(dbContext, [record], ct))[0]);
    }

    public static async Task<IResult> UpdateCaseAsync(
        Guid id, PursuitCaseUpdateRequest request, IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        var record = await dbContext.PursuitCases.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy vụ truy bắt." });
        if (request.Title is not null && Clean(request.Title, 200).Length > 0) record.Title = Clean(request.Title, 200);
        if (request.Description is not null) record.Description = Clean(request.Description, 2000);
        if (request.Status is PursuitStatuses.Closed && record.Status != PursuitStatuses.Closed)
        {
            record.Status = PursuitStatuses.Closed;
            record.ClosedAt = DateTimeOffset.UtcNow;
            var open = await dbContext.PursuitDispatches
                .Where(item => item.CaseId == id && item.Status != PursuitStatuses.DispatchCancelled && item.Status != PursuitStatuses.DispatchArrived)
                .ToListAsync(ct);
            foreach (var dispatch in open) { dispatch.Status = PursuitStatuses.DispatchCancelled; dispatch.UpdatedAt = DateTimeOffset.UtcNow; }
        }
        else if (request.Status is PursuitStatuses.Active)
        {
            record.Status = PursuitStatuses.Active;
            record.ClosedAt = null;
        }
        await dbContext.SaveChangesAsync(ct);
        await hubContext.Clients.Groups("support-reports", "incident-staff").SendAsync("PursuitChanged", new { CaseId = id }, ct);
        return Results.Ok((await BuildCaseResponsesAsync(dbContext, [record], ct))[0]);
    }

    public static async Task<IResult> CreateDispatchAsync(
        Guid id, DispatchRequest request, HttpContext context, AuthService authService,
        IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        var pursuit = await dbContext.PursuitCases.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, ct);
        if (pursuit is null || pursuit.Status != PursuitStatuses.Active)
            return Results.BadRequest(new { message = "Vụ truy bắt không còn hoạt động." });
        var username = Clean(request.PoliceUsername, 160);
        if (username.Length == 0) return Results.BadRequest(new { message = "Chọn cán bộ cần điều phối." });
        var lat = request.TargetLatitude ?? pursuit.LastLatitude;
        var lng = request.TargetLongitude ?? pursuit.LastLongitude;
        if (lat is not double tlat || lng is not double tlng || !ValidCoordinate(tlat, tlng))
            return Results.BadRequest(new { message = "Cần điểm đến (chọn trên bản đồ hoặc chờ có tin xác nhận)." });

        var actor = authService.GetActorSnapshot(context.User);
        var previous = await dbContext.PursuitDispatches
            .Where(item => item.CaseId == id && item.PoliceUsername == username &&
                           (item.Status == PursuitStatuses.DispatchAssigned || item.Status == PursuitStatuses.DispatchEnRoute))
            .ToListAsync(ct);
        foreach (var old in previous) { old.Status = PursuitStatuses.DispatchCancelled; old.UpdatedAt = DateTimeOffset.UtcNow; }

        var now = DateTimeOffset.UtcNow;
        var record = new PursuitDispatchRecord
        {
            Id = Guid.NewGuid(),
            CaseId = id,
            PoliceUsername = username,
            PoliceName = Clean(request.PoliceName, 160) is { Length: > 0 } name ? name : username,
            TargetLatitude = tlat,
            TargetLongitude = tlng,
            Note = Clean(request.Note, 500),
            AssignedBy = Clean(actor.DisplayName, 160),
            CreatedAt = now,
            UpdatedAt = now,
        };
        dbContext.PursuitDispatches.Add(record);
        await dbContext.SaveChangesAsync(ct);
        await hubContext.Clients.Groups("support-reports", "incident-staff").SendAsync("PursuitDispatchCreated",
            new { record.Id, record.CaseId, record.PoliceUsername }, ct);
        return Results.Ok(ToResponse(record, pursuit.Title));
    }

    public static async Task<IResult> UpdateDispatchAsync(
        Guid id, DispatchStatusRequest request, IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        if (!PursuitStatuses.IsDispatchStatus(request.Status)) return Results.BadRequest(new { message = "Trạng thái không hợp lệ." });
        var record = await dbContext.PursuitDispatches.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy lệnh điều phối." });
        record.Status = request.Status!;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        await hubContext.Clients.Groups("support-reports", "incident-staff").SendAsync("PursuitChanged", new { record.CaseId }, ct);
        return Results.Ok(record);
    }

    // ---------- Canh sat nhan lenh ----------

    public static async Task<IResult> GetMyDispatchesAsync(HttpContext context, AuthService authService, IncidentDbContext dbContext, CancellationToken ct)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var items = await dbContext.PursuitDispatches.AsNoTracking()
            .Where(item => item.PoliceUsername == actor.Username &&
                           (item.Status == PursuitStatuses.DispatchAssigned || item.Status == PursuitStatuses.DispatchEnRoute))
            .OrderByDescending(item => item.CreatedAt).ToListAsync(ct);
        var caseIds = items.Select(item => item.CaseId).Distinct().ToList();
        var cases = await dbContext.PursuitCases.AsNoTracking().Where(item => caseIds.Contains(item.Id)).ToListAsync(ct);
        var responses = await BuildCaseResponsesAsync(dbContext, cases, ct);
        return Results.Ok(items.Select(item => new
        {
            dispatch = ToResponse(item, cases.FirstOrDefault(c => c.Id == item.CaseId)?.Title ?? ""),
            pursuit = responses.FirstOrDefault(r => r.Id == item.CaseId),
        }));
    }

    public static async Task<IResult> UpdateMyDispatchAsync(
        Guid id, DispatchStatusRequest request, HttpContext context, AuthService authService,
        IncidentDbContext dbContext, IHubContext<IncidentHub> hubContext, CancellationToken ct)
    {
        if (request.Status is not (PursuitStatuses.DispatchEnRoute or PursuitStatuses.DispatchArrived))
            return Results.BadRequest(new { message = "Chỉ được báo đang tới hoặc đã tới." });
        var actor = authService.GetActorSnapshot(context.User);
        var record = await dbContext.PursuitDispatches.FirstOrDefaultAsync(item => item.Id == id && item.PoliceUsername == actor.Username, ct);
        if (record is null) return Results.NotFound(new { message = "Không tìm thấy lệnh điều phối." });
        record.Status = request.Status;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
        await hubContext.Clients.Groups("support-reports", "incident-staff").SendAsync("PursuitChanged", new { record.CaseId }, ct);
        return Results.Ok(record);
    }

    // ---------- Cong khai cho nguoi dan ----------

    public static async Task<IResult> GetPublicPursuitsAsync(IncidentDbContext dbContext, CancellationToken ct)
    {
        await EnsureSamplesAsync(dbContext, ct);
        var cases = await dbContext.PursuitCases.AsNoTracking()
            .Where(item => item.Status == PursuitStatuses.Active).OrderByDescending(item => item.LastSeenAt).Take(20).ToListAsync(ct);
        var ids = cases.Select(item => item.Id).ToList();
        var wantedIds = cases.Where(item => item.WantedPersonId.HasValue).Select(item => item.WantedPersonId!.Value).ToList();
        var wanted = await dbContext.WantedPersons.AsNoTracking().Where(item => wantedIds.Contains(item.Id)).ToListAsync(ct);
        var points = await dbContext.PursuitSightings.AsNoTracking()
            .Where(item => item.CaseId.HasValue && ids.Contains(item.CaseId.Value) && item.Status == PursuitStatuses.SightingConfirmed)
            .OrderBy(item => item.CreatedAt).ToListAsync(ct);
        return Results.Ok(cases.Select(item => new PublicPursuitResponse(
            item.Id, item.Title, item.Description, wanted.FirstOrDefault(w => w.Id == item.WantedPersonId),
            item.LastLatitude, item.LastLongitude, item.LastHeading, item.LastSeenAt,
            points.Where(p => p.CaseId == item.Id)
                .Select(p => new PublicPursuitPoint(p.Latitude, p.Longitude, p.HeadingDegrees, p.Direction, p.CreatedAt)).ToList())));
    }

    // ---------- Ho tro ----------

    private static async Task<List<PursuitCaseResponse>> BuildCaseResponsesAsync(IncidentDbContext dbContext, List<PursuitCaseRecord> cases, CancellationToken ct)
    {
        var ids = cases.Select(item => item.Id).ToList();
        var wantedIds = cases.Where(item => item.WantedPersonId.HasValue).Select(item => item.WantedPersonId!.Value).ToList();
        var wanted = await dbContext.WantedPersons.AsNoTracking().Where(item => wantedIds.Contains(item.Id)).ToListAsync(ct);
        var sightings = await dbContext.PursuitSightings.AsNoTracking()
            .Where(item => item.CaseId.HasValue && ids.Contains(item.CaseId.Value) && item.Status != PursuitStatuses.SightingRejected)
            .OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var dispatches = await dbContext.PursuitDispatches.AsNoTracking()
            .Where(item => ids.Contains(item.CaseId)).OrderByDescending(item => item.CreatedAt).ToListAsync(ct);
        return cases.Select(item => new PursuitCaseResponse(
            item.Id, item.Title, item.Description, item.WantedPersonId, wanted.FirstOrDefault(w => w.Id == item.WantedPersonId),
            item.Status, item.CreatedBy, item.LastLatitude, item.LastLongitude, item.LastHeading, item.LastSeenAt,
            item.CreatedAt, item.ClosedAt,
            sightings.Where(s => s.CaseId == item.Id).Select(ToResponse).ToList(),
            dispatches.Where(d => d.CaseId == item.Id).Select(d => ToResponse(d, item.Title)).ToList())).ToList();
    }

    private static async Task RefreshCaseLastPointAsync(IncidentDbContext dbContext, Guid caseId, CancellationToken ct)
    {
        var pursuit = await dbContext.PursuitCases.FirstOrDefaultAsync(item => item.Id == caseId, ct);
        if (pursuit is null) return;
        var lastTwo = await dbContext.PursuitSightings.AsNoTracking()
            .Where(item => item.CaseId == caseId && item.Status == PursuitStatuses.SightingConfirmed)
            .OrderByDescending(item => item.CreatedAt).Take(2).ToListAsync(ct);
        if (lastTwo.Count == 0)
        {
            pursuit.LastLatitude = pursuit.LastLongitude = pursuit.LastHeading = null;
            pursuit.LastSeenAt = null;
        }
        else
        {
            var latest = lastTwo[0];
            pursuit.LastLatitude = latest.Latitude;
            pursuit.LastLongitude = latest.Longitude;
            pursuit.LastSeenAt = latest.CreatedAt;
            // Huong chay: uu tien huong di chuyen giua 2 diem cuoi, neu khong co thi lay huong la ban nguoi dan gui.
            pursuit.LastHeading = lastTwo.Count == 2 && Distance(lastTwo[1].Latitude, lastTwo[1].Longitude, latest.Latitude, latest.Longitude) > 30
                ? Bearing(lastTwo[1].Latitude, lastTwo[1].Longitude, latest.Latitude, latest.Longitude)
                : latest.HeadingDegrees;
        }
        await dbContext.SaveChangesAsync(ct);
    }

    private static PursuitSightingResponse ToResponse(PursuitSightingRecord item) => new(
        item.Id, item.CaseId, item.WantedPersonId, item.ReporterName, item.Latitude, item.Longitude, item.AccuracyMeters,
        item.HeadingDegrees, item.Direction, item.Note, item.PhotoUrl is null ? null : IncidentPhotoAccess.Sign(item.PhotoUrl),
        item.Mode, item.Status, item.ReviewedBy, item.ReviewedAt, item.CreatedAt);

    private static PursuitDispatchResponse ToResponse(PursuitDispatchRecord item, string caseTitle) => new(
        item.Id, item.CaseId, caseTitle, item.PoliceUsername, item.PoliceName, item.TargetLatitude, item.TargetLongitude,
        item.Note, item.Status, item.AssignedBy, item.CreatedAt, item.UpdatedAt);

    // Du lieu mau: ten va thong tin hu cau, khong co anh nguoi that. Ghi ro "DỮ LIỆU MẪU".
    private static async Task EnsureSamplesAsync(IncidentDbContext dbContext, CancellationToken ct)
    {
        if (await dbContext.WantedPersons.AnyAsync(ct) || await dbContext.TrafficCameras.AnyAsync(ct)) return;
        var now = DateTimeOffset.UtcNow;
        const string sampleNote = "DỮ LIỆU MẪU để trình diễn, không phải người thật. Danh sách truy nã chính thức: ứng dụng VNeID > Thông tin truy nã.";
        var samples = new[]
        {
            new WantedPersonRecord { FullName = "Nguyễn Văn A (mẫu)", Alias = "A Sẹo", BirthYear = 1990, Gender = "Nam", Crime = "Cướp giật tài sản", DangerLevel = "nguy_hiem", Features = "Cao khoảng 1m70, sẹo dài ở má trái, hay đi xe máy tay ga màu đen.", LastKnownArea = "Quận Bình Thạnh, TP.HCM" },
            new WantedPersonRecord { FullName = "Trần Thị B (mẫu)", Alias = "", BirthYear = 1995, Gender = "Nữ", Crime = "Lừa đảo chiếm đoạt tài sản qua mạng", DangerLevel = "thuong", Features = "Tóc ngắn, đeo kính, giọng miền Tây.", LastKnownArea = "TP. Thủ Đức, TP.HCM" },
            new WantedPersonRecord { FullName = "Lê Văn C (mẫu)", Alias = "C Đen", BirthYear = 1987, Gender = "Nam", Crime = "Cố ý gây thương tích", DangerLevel = "dac_biet", Features = "Xăm hình rồng ở cánh tay phải, dáng người to, da ngăm.", LastKnownArea = "Quận 1, TP.HCM" },
        };
        foreach (var item in samples)
        {
            item.Id = Guid.NewGuid();
            item.IsSample = true;
            item.IsActive = true;
            item.SourceNote = sampleNote;
            item.CreatedAt = item.UpdatedAt = now;
        }
        dbContext.WantedPersons.AddRange(samples);

        const string portal = "https://giaothong.hochiminhcity.gov.vn/";
        const string source = "Cổng thông tin giao thông TP.HCM (mở xem trên trang chính thức)";
        var cameras = new (string Name, double Lat, double Lng)[]
        {
            ("Điện Biên Phủ - Đinh Tiên Hoàng", 10.7998, 106.6990),
            ("Ngã tư Hàng Xanh", 10.8017, 106.7113),
            ("Cầu Sài Gòn", 10.7983, 106.7247),
            ("Nguyễn Thị Minh Khai - Hai Bà Trưng", 10.7882, 106.6970),
            ("Võ Văn Kiệt - Hàm Nghi", 10.7690, 106.7045),
        };
        dbContext.TrafficCameras.AddRange(cameras.Select(cam => new TrafficCameraRecord
        {
            Id = Guid.NewGuid(), Name = cam.Name, Latitude = cam.Lat, Longitude = cam.Lng,
            PageUrl = portal, RefreshSeconds = 15, Source = source, IsActive = true, CreatedAt = now,
        }));

        // Mot vu truy bat mau: doi tuong chay doc Dien Bien Phu ve huong Hang Xanh.
        var sampleCase = new PursuitCaseRecord
        {
            Id = Guid.NewGuid(), Title = "Truy bắt Nguyễn Văn A (mẫu)", WantedPersonId = samples[0].Id,
            Description = "DỮ LIỆU MẪU: đối tượng đi xe tay ga đen, chạy dọc Điện Biên Phủ về hướng Hàng Xanh.",
            CreatedBy = "Dữ liệu mẫu", CreatedAt = now.AddMinutes(-12),
        };
        dbContext.PursuitCases.Add(sampleCase);
        var path = new (double Lat, double Lng, double Heading, string Dir, int MinutesAgo)[]
        {
            (10.7934, 106.6915, 50, "Hướng Đinh Tiên Hoàng", 10),
            (10.7972, 106.6960, 48, "Hướng Đinh Tiên Hoàng", 7),
            (10.7999, 106.6992, 60, "Về phía Hàng Xanh", 4),
        };
        foreach (var point in path)
        {
            dbContext.PursuitSightings.Add(new PursuitSightingRecord
            {
                Id = Guid.NewGuid(), CaseId = sampleCase.Id, WantedPersonId = samples[0].Id,
                ReporterUsername = "sample", ReporterName = "Dữ liệu mẫu", Latitude = point.Lat, Longitude = point.Lng,
                HeadingDegrees = point.Heading, Direction = point.Dir, Note = "Tin mẫu để trình diễn.", Mode = "photo",
                Status = PursuitStatuses.SightingConfirmed, ReviewedBy = "Dữ liệu mẫu",
                ReviewedAt = now.AddMinutes(-point.MinutesAgo), CreatedAt = now.AddMinutes(-point.MinutesAgo),
            });
        }
        await dbContext.SaveChangesAsync(ct);
        await RefreshCaseLastPointAsync(dbContext, sampleCase.Id, ct);
    }

    private static int DangerRank(string level) => level switch { "dac_biet" => 3, "nguy_hiem" => 2, _ => 1 };

    private static string Clean(string? value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static string Clean(Microsoft.Extensions.Primitives.StringValues value, int max) => Clean(value.ToString(), max);

    private static bool TryDouble(Microsoft.Extensions.Primitives.StringValues value, out double result) =>
        double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out result) && double.IsFinite(result);

    private static bool ValidCoordinate(double lat, double lng) => lat is >= -90 and <= 90 && lng is >= -180 and <= 180;

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string Fold(string value) => Utils.TextNormalizationUtils.RemoveDiacritics(value).ToLowerInvariant();

    private static double Distance(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = 6371000;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLng = (lng2 - lng1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * r * Math.Asin(Math.Sqrt(a));
    }

    private static double Bearing(double lat1, double lng1, double lat2, double lng2)
    {
        var p1 = lat1 * Math.PI / 180;
        var p2 = lat2 * Math.PI / 180;
        var dl = (lng2 - lng1) * Math.PI / 180;
        var y = Math.Sin(dl) * Math.Cos(p2);
        var x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }
}
