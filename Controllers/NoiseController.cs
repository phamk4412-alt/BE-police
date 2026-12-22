using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;

namespace PoliceBackend.Controllers;

// Bao an tieng on (karaoke, loa keo...): dien thoai nguoi dan do muc on (dBA uoc tinh), tan so troi (Hz),
// ghi am 2-3 phut roi gui len. Backend tao vu viec "Tieng on" cho canh sat va luu file ghi am trong database.
// Nguong theo QCVN 26:2025/BNNMT, khu vuc nha o: 55 dBA (06-18h), 50 dBA (18-22h), 45 dBA (22-06h).
// Dien thoai khong phai may do muc am loai 1 da kiem dinh, nen day la bang chung ban dau de canh sat xuong do lai.
public static class NoiseController
{
    public const string Source = "noise";
    public const string Category = "Tiếng ồn";
    private const int MaxAudioBytes = 8 * 1024 * 1024;
    private const int MaxSamples = 900;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public const string Disclaimer =
        "Số đo từ micro điện thoại (đã ước tính theo thang A), dùng làm bằng chứng ban đầu và căn cứ để lực lượng chức năng xác minh. " +
        "Kết luận xử phạt cần đo lại bằng máy đo mức âm loại 1 đã kiểm định theo QCVN 26:2025/BNNMT.";

    public static (double Limit, string Period) LimitAt(DateTimeOffset time)
    {
        var hour = time.ToOffset(VietnamOffset).Hour;
        return hour switch
        {
            >= 6 and < 18 => (55, "ban ngày (06h–18h)"),
            >= 18 and < 22 => (50, "buổi tối (18h–22h)"),
            _ => (45, "ban đêm (22h–06h)")
        };
    }

    public static async Task<IResult> CreateAsync(
        [FromForm] CreateNoiseReportRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        AuditService auditService,
        AuthService authService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var form = await context.Request.ReadFormAsync(cancellationToken);
        var audioFile = form.Files.GetFile("audio");
        if (audioFile is null || audioFile.Length == 0)
            return Results.BadRequest(new { message = "Cần gửi kèm đoạn ghi âm." });
        if (audioFile.Length > MaxAudioBytes)
            return Results.BadRequest(new { message = "Đoạn ghi âm quá lớn (tối đa 8 MB)." });

        byte[] audio;
        using (var stream = new MemoryStream((int)audioFile.Length))
        {
            await audioFile.CopyToAsync(stream, cancellationToken);
            audio = stream.ToArray();
        }
        var contentType = DetectAudioType(audio);
        if (contentType is null)
            return Results.BadRequest(new { message = "Tệp ghi âm không đúng định dạng (m4a, webm, ogg, wav)." });

        if (!double.IsFinite(request.DurationSeconds) || request.DurationSeconds < 10 || request.DurationSeconds > 900)
            return Results.BadRequest(new { message = "Đoạn ghi âm phải dài từ 10 giây đến 15 phút." });
        if (!IsLevel(request.Laeq) || !IsLevel(request.Lmax) || !IsLevel(request.L90))
            return Results.BadRequest(new { message = "Số đo tiếng ồn không hợp lệ." });

        var address = request.Address?.Trim();
        var note = request.Note?.Trim();
        if (address?.Length > 500 || note?.Length > 1000 || request.Device?.Length > 200 || request.Samples?.Length > 20000)
            return Results.BadRequest(new { message = "Thông tin gửi kèm quá dài." });

        double[] samples = [];
        if (!string.IsNullOrWhiteSpace(request.Samples))
        {
            try { samples = JsonSerializer.Deserialize<double[]>(request.Samples, Json) ?? []; }
            catch (JsonException) { return Results.BadRequest(new { message = "Chuỗi số đo không hợp lệ." }); }
        }
        samples = samples.Where(IsLevel).Take(MaxSamples).Select(value => Math.Round(value, 1)).ToArray();

        var now = DateTimeOffset.UtcNow;
        var startedAt = request.StartedAt == default || request.StartedAt > now.AddMinutes(5) || request.StartedAt < now.AddDays(-1)
            ? now.AddSeconds(-request.DurationSeconds)
            : request.StartedAt;
        var (limit, period) = LimitAt(startedAt);
        var laeq = Math.Round(request.Laeq, 1);
        var exceedBy = Math.Round(Math.Max(0, laeq - limit), 1);
        var metrics = new NoiseMetrics(
            startedAt,
            Math.Round(request.DurationSeconds, 1),
            laeq,
            Math.Round(request.Lmax, 1),
            Math.Round(request.L90, 1),
            Math.Round(Math.Clamp(request.DominantHz, 0, 24000)),
            Math.Round(Math.Clamp(request.LowFrequencyShare, 0, 1), 2),
            limit,
            period,
            exceedBy,
            samples.Count(value => value > limit),
            Math.Round(Math.Clamp(request.CalibrationOffset, -200, 200), 1),
            samples,
            request.Device?.Trim(),
            note);

        var localStart = startedAt.ToOffset(VietnamOffset);
        var shortPeriod = period.Split(" (")[0];
        var title = exceedBy > 0
            ? Inv($"Tiếng ồn {laeq:0.#} dBA, vượt ngưỡng {exceedBy:0.#} dBA ({shortPeriod})")
            : Inv($"Tiếng ồn {laeq:0.#} dBA ({shortPeriod})");
        var verdict = exceedBy > 0
            ? Inv($"Vượt {exceedBy:0.#} dBA, {metrics.SecondsOverLimit} giây trên ngưỡng.")
            : "Chưa vượt ngưỡng.";
        var detail = new StringBuilder()
            .AppendLine(Inv($"Ghi âm lúc {localStart:HH:mm dd/MM/yyyy}, dài {FormatDuration(metrics.DurationSeconds)}."))
            .AppendLine(Inv($"Mức ồn trung bình (LAeq) {laeq:0.#} dBA, cao nhất {metrics.Lmax:0.#} dBA, nền {metrics.L90:0.#} dBA."))
            .AppendLine(Inv($"Tần số trội khoảng {metrics.DominantHz:0} Hz, âm trầm chiếm {metrics.LowFrequencyShare * 100:0}% năng lượng."))
            .AppendLine(Inv($"Ngưỡng QCVN 26:2025 khu nhà ở {period}: {limit:0} dBA. ") + verdict);
        if (!string.IsNullOrEmpty(note)) detail.AppendLine("Người dân ghi chú: " + note);
        detail.Append("Lưu ý: số đo từ điện thoại, cần đo lại bằng máy chuyên dụng khi xử phạt.");

        var incidentRequest = new CreateIncidentRequest
        {
            Title = title,
            Detail = detail.ToString(),
            Category = Category,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            Address = address
        };
        if (!incidentService.TryBuildIncident(incidentRequest, actor, out var incident, out _, out var error))
            return Results.BadRequest(new { message = error });

        var draft = incident!;
        draft.Source = Source;
        draft.Status = IncidentStatuses.MoiTiepNhan;
        if (request.SubmissionId is Guid submissionId)
        {
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"noise:{actor.Username.ToUpperInvariant()}:{submissionId:D}"));
            draft.Id = new Guid(digest.AsSpan(0, 16));
            var previous = await dbContext.Incidents.AsNoTracking().FirstOrDefaultAsync(item => item.Id == draft.Id, cancellationToken);
            if (previous is not null) return Results.Ok(new { message = "Báo cáo đã được tiếp nhận.", incident = previous.ToResponse() });
        }
        if (!string.IsNullOrEmpty(address))
            draft.CaptureMetadata = JsonSerializer.Serialize(new { address, photos = Array.Empty<object>() }, Json);

        dbContext.Incidents.Add(draft);
        dbContext.NoiseRecordings.Add(new NoiseRecordingRecord
        {
            Id = draft.Id,
            ContentType = contentType,
            Data = audio,
            DurationSeconds = metrics.DurationSeconds,
            Metrics = JsonSerializer.Serialize(metrics, Json),
            CreatedAt = now
        });
        await auditService.WriteAsync(
            dbContext,
            context,
            action: AuditActions.CreateIncident,
            entityType: AuditEntities.Incident,
            entityId: draft.Id.ToString(),
            summary: "Bao an tieng on.",
            detail: Inv($"{actor.DisplayName} gui ghi am tieng on {laeq:0.#} dBA (nguong {limit:0})."),
            actor: actor,
            saveChanges: false,
            cancellationToken: cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await incidentService.BroadcastCreatedAsync(hubContext, draft, cancellationToken);

        return Results.Ok(new
        {
            message = exceedBy > 0
                ? "Đã gửi báo cáo tiếng ồn. Công an khu vực sẽ xuống xác minh."
                : "Đã gửi báo cáo tiếng ồn.",
            incident = draft.ToResponse(),
            noise = ToResponse(draft.Id, metrics, contentType, audio.Length)
        });
    }

    public static async Task<IResult> GetAsync(
        Guid id,
        HttpContext context,
        IncidentDbContext dbContext,
        AuthService authService,
        CancellationToken cancellationToken)
    {
        if (!await CanSeeAsync(id, context, dbContext, authService, cancellationToken))
            return Results.NotFound(new { message = "Không tìm thấy báo cáo tiếng ồn." });
        var row = await dbContext.NoiseRecordings.AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new { item.Metrics, item.ContentType, Bytes = item.Data.Length })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null) return Results.NotFound(new { message = "Không tìm thấy báo cáo tiếng ồn." });
        var metrics = JsonSerializer.Deserialize<NoiseMetrics>(row.Metrics, Json)!;
        return Results.Ok(ToResponse(id, metrics, row.ContentType, row.Bytes));
    }

    public static async Task<IResult> GetAudioAsync(
        Guid id,
        HttpContext context,
        IncidentDbContext dbContext,
        AuthService authService,
        CancellationToken cancellationToken)
    {
        if (!await CanSeeAsync(id, context, dbContext, authService, cancellationToken))
            return Results.NotFound();
        var row = await dbContext.NoiseRecordings.AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new { item.Data, item.ContentType })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null) return Results.NotFound();
        var extension = row.ContentType switch { "audio/webm" => "webm", "audio/ogg" => "ogg", "audio/wav" => "wav", _ => "m4a" };
        return Results.File(row.Data, row.ContentType, $"tieng-on-{id.ToString()[..8]}.{extension}", enableRangeProcessing: true);
    }

    private static async Task<bool> CanSeeAsync(
        Guid id, HttpContext context, IncidentDbContext dbContext, AuthService authService, CancellationToken cancellationToken)
    {
        if (!context.User.IsInRole(AppRoles.User)) return true;
        var username = authService.GetActorSnapshot(context.User).Username;
        return await dbContext.Incidents.AsNoTracking().AnyAsync(item => item.Id == id && item.ReporterPhone == username, cancellationToken);
    }

    private static NoiseReportResponse ToResponse(Guid id, NoiseMetrics metrics, string contentType, int bytes) =>
        new(id, metrics, contentType, metrics.DurationSeconds, bytes, $"/api/noise-reports/{id}/audio", Disclaimer);

    private static string Inv(FormattableString value) => FormattableString.Invariant(value);

    private static bool IsLevel(double value) => double.IsFinite(value) && value is >= 0 and <= 160;

    private static string FormatDuration(double seconds)
    {
        var total = (int)Math.Round(seconds);
        return total >= 60 ? $"{total / 60} phút {total % 60:00} giây" : $"{total} giây";
    }

    // Nhan dien dinh dang theo byte dau tep, khong tin Content-Type tu client.
    public static string? DetectAudioType(byte[] data)
    {
        if (data.Length < 12) return null;
        if (data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p') return "audio/mp4";
        if (data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3) return "audio/webm";
        if (data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S') return "audio/ogg";
        if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E')
            return "audio/wav";
        return null;
    }
}
