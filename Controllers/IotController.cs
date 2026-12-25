using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;
using PoliceBackend.Utils;

namespace PoliceBackend.Controllers;

// Luong camera IoT:
// radar thay nguoi -> ESP32 chup anh gui len -> AI xem co nguy hiem khong
// -> neu nguy hiem, ESP32 chup them 1 anh -> AI xem lai -> van nguy hiem thi bao Ho tro
// -> Ho tro goi dien cho nguoi lien he cua camera -> 3 lan khong nghe may (hoac xac nhan nguy hiem) thi chuyen Canh sat.
public static class IotController
{
    public const string DeviceKeyHeader = "X-Device-Key";
    public const string SourcePending = "iot";
    public const string SourceForwarded = "iot_police";
    private const int MaxImageBytes = 3 * 1024 * 1024;
    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web);

    // ---------- Thiet bi gui anh ----------

    // aiSummary/aiDangerous: thiet bi da tu phan tich anh (vd script tren laptop kiem tra 2 lan) thi gui kem,
    // backend dung ket qua do, khong goi LM Studio va khong can buoc chup lai.
    public static async Task<IResult> ReceiveMotionAsync(
        Guid? confirm,
        string? aiSummary,
        bool? aiDangerous,
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        IotDangerAnalyzer analyzer,
        IotEventTracker tracker,
        AuditService auditService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var (device, denied) = await FindDeviceAsync(context, dbContext, cancellationToken);
        if (device is null) return denied!;

        var jpeg = await ReadBodyAsync(context.Request, cancellationToken);
        if (jpeg is null || IncidentPhotoMetadata.GetExtension(jpeg) != ".jpg")
            return Results.BadRequest(new { message = "Cần gửi 1 ảnh JPEG (Content-Type: image/jpeg, tối đa 3MB)." });

        var firstLook = confirm is Guid eventId ? tracker.TakeFirstLook(device.Id, eventId) : null;
        if (firstLook is null && !tracker.TryStartEvent(device.Id, out var retryAfter))
        {
            return Results.Ok(new IotMotionResult("cooldown", false, "Camera vừa gửi ảnh, chờ thêm.", RetryAfterSeconds: retryAfter));
        }

        var fromDevice = !string.IsNullOrWhiteSpace(aiSummary);
        var assessment = fromDevice
            ? IotDangerAnalyzer.FromDevice(aiSummary!.Trim(), aiDangerous ?? true)
            : await analyzer.AnalyzeAsync(jpeg, isSecondLook: firstLook is not null, cancellationToken);
        device.LastSeenAt = DateTimeOffset.UtcNow;
        IotMotionResult result;

        if (!fromDevice && firstLook is null && assessment.AiAvailable && assessment.Dangerous)
        {
            // Lan 1 thay nguy hiem: bao camera chup them 1 anh de chac chan.
            var newEventId = tracker.RememberFirstLook(device.Id, jpeg, assessment.Summary);
            device.LastResult = Truncate("Lần 1 nghi nguy hiểm, chờ ảnh lần 2: " + assessment.Summary, 500);
            result = new IotMotionResult("confirm", true, assessment.Summary, EventId: newEventId);
        }
        else if (assessment.Dangerous || !assessment.AiAvailable)
        {
            // Lan 2 van nguy hiem, hoac AI khong chay duoc: bao Ho tro de nguoi that kiem tra.
            IncidentRecord incident;
            try
            {
                incident = await CreateAlertAsync(
                    device, firstLook, jpeg, assessment, environment, dbContext, auditService, context, cancellationToken);
                device.LastResult = Truncate("Đã báo Hỗ trợ: " + assessment.Summary, 500);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("IotController").LogError(error, "Cannot create IoT alert.");
                var detail = error.GetBaseException();
                return Results.Json(new { message = $"Không tạo được cảnh báo: {detail.GetType().Name}: {detail.Message}" },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
            await hubContext.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, cancellationToken);
            await hubContext.Clients.Group("support-reports").SendAsync("IotAlertCreated", new { incident.Id, device = device.Name }, cancellationToken);
            return Results.Ok(new IotMotionResult("alerted", assessment.Dangerous, assessment.Summary, IncidentId: incident.Id));
        }
        else
        {
            device.LastResult = Truncate((firstLook is null ? "An toàn: " : "Ảnh lần 2 không còn nguy hiểm: ") + assessment.Summary, 500);
            result = new IotMotionResult("ignore", false, assessment.Summary);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok(result);
    }

    // Camera (hoac script tren laptop) bao "van dang chay" dinh ky de trang Giam sat IoT biet thiet bi truc tuyen.
    public static async Task<IResult> HeartbeatAsync(
        HttpContext context,
        IncidentDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var (device, denied) = await FindDeviceAsync(context, dbContext, cancellationToken);
        if (device is null) return denied!;
        device.LastSeenAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok(new { ok = true, device = device.Name, lastSeenAt = device.LastSeenAt });
    }

    internal static async Task<(IotDeviceRecord? Device, IResult? Denied)> FindDeviceAsync(
        HttpContext context,
        IncidentDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var key = context.Request.Headers[DeviceKeyHeader].ToString().Trim();
        if (key.Length == 0)
            return (null, Results.Json(new { message = "Thiếu khóa thiết bị." }, statusCode: StatusCodes.Status401Unauthorized));
        var keyHash = HashKey(key);
        var device = await dbContext.IotDevices.FirstOrDefaultAsync(item => item.KeyHash == keyHash, cancellationToken);
        if (device is null || !device.IsActive)
            return (null, Results.Json(new { message = "Khóa thiết bị không đúng hoặc thiết bị đã bị tắt." }, statusCode: StatusCodes.Status401Unauthorized));
        return (device, null);
    }

    private static async Task<IncidentRecord> CreateAlertAsync(
        IotDeviceRecord device,
        IotEventTracker.PendingLook? firstLook,
        byte[] jpeg,
        IotDangerAssessment assessment,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        AuditService auditService,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var images = firstLook is null ? new[] { jpeg } : new[] { firstLook.Jpeg, jpeg };
        var uploadRoot = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads");
        var photos = new List<CapturePhoto>();
        try
        {
            Directory.CreateDirectory(uploadRoot);
            for (var index = 0; index < images.Length; index++)
            {
                var fileName = $"{Guid.NewGuid():N}.jpg";
                dbContext.StoredUploads.Add(new StoredUploadRecord
                {
                    FileName = fileName, ContentType = "image/jpeg", Bytes = images[index], CreatedAt = now,
                });
                await File.WriteAllBytesAsync(Path.Combine(uploadRoot, fileName), images[index], cancellationToken);
                var takenAt = index == 0 && firstLook is not null ? firstLook.CreatedAt : now;
                photos.Add(new CapturePhoto($"/uploads/{fileName}", takenAt.ToString("O"), "iot_camera",
                    device.Latitude, device.Longitude, "iot_device"));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Khong luu duoc anh van phai bao Ho tro, chi thieu anh.
            context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("IotController").LogError(error, "Cannot save IoT photo to {UploadRoot}.", uploadRoot);
        }

        var summary = assessment.AiAvailable
            ? (firstLook is null ? assessment.Summary : $"Ảnh 1: {firstLook.Summary}\nẢnh 2: {assessment.Summary}")
            : "AI chưa phân tích được ảnh (" + assessment.Summary + "). Cần Hỗ trợ xem ảnh và gọi xác nhận.";

        var detail = $"Camera \"{device.Name}\" phát hiện người qua radar.\n{summary}\n" +
                     $"Liên hệ tại chỗ: {device.ContactName} - {device.ContactPhone}.";
        var iotInfo = new IotCaptureInfo(device.Id, device.Name, device.ContactName, device.ContactPhone,
            Truncate(summary, 1000), assessment.AiAvailable);

        var incident = new IncidentRecord
        {
            Id = Guid.NewGuid(),
            Title = Truncate($"Camera {device.Name}: nghi có nguy hiểm", 160),
            Detail = Truncate(detail, 4000),
            Category = "Cảnh báo camera IoT",
            Latitude = device.Latitude,
            Longitude = device.Longitude,
            District = GeoLocationUtils.ResolveDistrict(device.Latitude, device.Longitude),
            TimeLabel = DateTimeOffset.Now.ToString("HH:mm", CultureInfo.InvariantCulture),
            Status = IncidentStatuses.ChoXacNhan,
            Source = SourcePending,
            ReporterName = Truncate("Camera " + device.Name, 120),
            ReporterPhone = device.ContactPhone,
            LastUpdatedBy = Truncate("Camera " + device.Name, 120),
            ImageUrls = string.Join(",", photos.Select(photo => photo.Url)),
            CaptureMetadata = JsonSerializer.Serialize(
                new { address = device.Address, photos, iot = iotInfo }, MetadataJson),
            CreatedAt = now,
            UpdatedAt = now,
        };
        dbContext.Incidents.Add(incident);
        await auditService.WriteAsync(
            dbContext,
            context,
            action: AuditActions.IotAlert,
            entityType: AuditEntities.Incident,
            entityId: incident.Id.ToString(),
            summary: "Camera IoT bao nguy hiem.",
            detail: Truncate($"Camera {device.Name} gui canh bao: {summary}", 2000),
            actor: new ActorSnapshot("iot:" + device.Id, Truncate("Camera " + device.Name, 160), "Device"),
            saveChanges: false,
            cancellationToken: cancellationToken);
        return incident;
    }

    // ---------- Ho tro goi dien xac nhan ----------

    public static async Task<IResult> AddCallAttemptAsync(
        Guid id,
        IotCallAttemptRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        AuditService auditService,
        AuthService authService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var outcome = request.Outcome?.Trim().ToLowerInvariant();
        if (!IotCallOutcomes.IsValid(outcome))
            return Results.BadRequest(new { message = "Kết quả gọi phải là no_answer, safe hoặc danger." });

        var incident = await dbContext.Incidents.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null) return Results.NotFound(new { message = "Không tìm thấy cảnh báo." });
        if (incident.Source != SourcePending || incident.Status != IncidentStatuses.ChoXacNhan)
            return Results.Conflict(new { message = "Cảnh báo này đã được xử lý hoặc đã chuyển Cảnh sát." });

        var actor = authService.GetActorSnapshot(context.User);
        var now = DateTimeOffset.UtcNow;
        dbContext.IotCallAttempts.Add(new IotCallAttemptRecord
        {
            Id = Guid.NewGuid(),
            IncidentId = id,
            Outcome = outcome!,
            Note = Truncate(request.Note?.Trim() ?? string.Empty, 500),
            SupportName = Truncate(actor.DisplayName, 160),
            CreatedAt = now,
        });

        var missedCalls = await dbContext.IotCallAttempts.CountAsync(
            item => item.IncidentId == id && item.Outcome == IotCallOutcomes.NoAnswer, cancellationToken)
            + (outcome == IotCallOutcomes.NoAnswer ? 1 : 0);

        var forward = outcome == IotCallOutcomes.Danger ||
                      (outcome == IotCallOutcomes.NoAnswer && missedCalls >= IotCallOutcomes.MaxAttempts);
        string auditText;
        if (forward)
        {
            var reason = outcome == IotCallOutcomes.Danger
                ? "người liên hệ xác nhận có nguy hiểm"
                : $"gọi {missedCalls} lần không liên lạc được";
            incident.Status = IncidentStatuses.MoiTiepNhan;
            incident.Source = SourceForwarded;
            incident.Detail = Truncate($"{incident.Detail}\n[Hỗ trợ {actor.DisplayName} chuyển Cảnh sát: {reason}.]", 4000);
            auditText = $"{actor.DisplayName} chuyen canh bao IoT cho Canh sat ({reason}).";
        }
        else if (outcome == IotCallOutcomes.Safe)
        {
            incident.Status = IncidentStatuses.DaXuLy;
            incident.Detail = Truncate($"{incident.Detail}\n[Hỗ trợ {actor.DisplayName}: người liên hệ xác nhận an toàn, báo nhầm.]", 4000);
            auditText = $"{actor.DisplayName} xac nhan canh bao IoT la bao nham.";
        }
        else
        {
            auditText = $"{actor.DisplayName} goi lan {missedCalls}/{IotCallOutcomes.MaxAttempts} khong nghe may.";
        }

        incident.LastUpdatedBy = Truncate(actor.DisplayName, 120);
        incident.UpdatedAt = now;
        await auditService.WriteAsync(
            dbContext,
            context,
            action: AuditActions.IotCallAttempt,
            entityType: AuditEntities.Incident,
            entityId: id.ToString(),
            summary: forward ? "Chuyen canh bao IoT cho Canh sat." : "Ghi ket qua goi xac nhan IoT.",
            detail: auditText,
            actor: actor,
            saveChanges: false,
            cancellationToken: cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (forward)
        {
            // Bay gio Canh sat moi nhan duoc vu viec, nhu mot bao cao moi.
            await hubContext.Clients.Group("incident-staff").SendAsync("IncidentCreated", incident.ToResponse(), cancellationToken);
        }
        await hubContext.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, cancellationToken);

        var updated = await incidentService.GetSupportIncidentByIdAsync(dbContext, id, cancellationToken);
        return Results.Ok(new { forwardedToPolice = forward, missedCalls, incident = updated });
    }

    // ---------- Admin quan ly thiet bi ----------

    public static async Task<IResult> GetDevicesAsync(IncidentDbContext dbContext, CancellationToken cancellationToken)
    {
        var devices = await dbContext.IotDevices.AsNoTracking().OrderBy(item => item.CreatedAt).ToListAsync(cancellationToken);
        return Results.Ok(devices.Select(item => ToResponse(item)).ToArray());
    }

    public static async Task<IResult> CreateDeviceAsync(
        IotDeviceRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        AuditService auditService,
        CancellationToken cancellationToken)
    {
        if (!TryValidate(request, out var error)) return Results.BadRequest(new { message = error });
        var key = NewKey();
        var device = new IotDeviceRecord
        {
            Id = Guid.NewGuid(),
            KeyHash = HashKey(key),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Apply(device, request);
        dbContext.IotDevices.Add(device);
        await auditService.WriteAsync(dbContext, context, AuditActions.IotDeviceChange, AuditEntities.Admin, device.Id.ToString(),
            "Them camera IoT.", $"Them camera {device.Name}.", saveChanges: false, cancellationToken: cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(device, key));
    }

    public static async Task<IResult> UpdateDeviceAsync(
        Guid id,
        IotDeviceRequest request,
        IncidentDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!TryValidate(request, out var error)) return Results.BadRequest(new { message = error });
        var device = await dbContext.IotDevices.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (device is null) return Results.NotFound(new { message = "Không tìm thấy camera." });
        Apply(device, request);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(device));
    }

    public static async Task<IResult> RotateKeyAsync(Guid id, IncidentDbContext dbContext, CancellationToken cancellationToken)
    {
        var device = await dbContext.IotDevices.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (device is null) return Results.NotFound(new { message = "Không tìm thấy camera." });
        var key = NewKey();
        device.KeyHash = HashKey(key);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(device, key));
    }

    public static async Task<IResult> DeleteDeviceAsync(Guid id, IncidentDbContext dbContext, CancellationToken cancellationToken)
    {
        var device = await dbContext.IotDevices.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (device is null) return Results.NotFound(new { message = "Không tìm thấy camera." });
        dbContext.IotDevices.Remove(device);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    // ---------- Ham phu ----------

    private static bool TryValidate(IotDeviceRequest request, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(request.Name)) error = "Cần nhập tên camera.";
        else if (string.IsNullOrWhiteSpace(request.ContactPhone)) error = "Cần số điện thoại người liên hệ để Hỗ trợ gọi xác nhận.";
        else if (!GeoLocationUtils.IsWithinCoverage(request.Latitude, request.Longitude))
            error = "Tọa độ camera không hợp lệ hoặc nằm ngoài khu vực hỗ trợ.";
        return error is null;
    }

    private static void Apply(IotDeviceRecord device, IotDeviceRequest request)
    {
        device.Name = Truncate(request.Name!.Trim(), 120);
        device.Latitude = request.Latitude;
        device.Longitude = request.Longitude;
        device.Address = Truncate(request.Address?.Trim() ?? string.Empty, 500);
        device.ContactName = Truncate(request.ContactName?.Trim() ?? string.Empty, 120);
        device.ContactPhone = Truncate(request.ContactPhone!.Trim(), 32);
        device.IsActive = request.IsActive ?? true;
    }

    private static IotDeviceResponse ToResponse(IotDeviceRecord device, string? key = null) => new(
        device.Id, device.Name, device.Latitude, device.Longitude, device.Address, device.ContactName,
        device.ContactPhone, device.IsActive, device.LastSeenAt, device.LastResult, device.CreatedAt, key);

    private static string NewKey() => "iot_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static string HashKey(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength is > MaxImageBytes) return null;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxImageBytes) return null;
        }
        return buffer.Length == 0 ? null : buffer.ToArray();
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
