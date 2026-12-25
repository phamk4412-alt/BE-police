using System.Text.Json;
using PoliceBackend.Services;

namespace PoliceBackend.Models;

public static class ModelMappingExtensions
{
    public static NewsResponse ToResponse(this NewsRecord news) => new(
        news.Id,
        news.Title,
        news.Summary,
        news.Content,
        news.ThumbnailUrl,
        news.Category,
        news.IsFeatured,
        news.FeaturedOrder,
        news.Status.ToLowerInvariant(),
        news.PublishedAt,
        news.CreatedAt,
        news.UpdatedAt,
        news.CreatedBy,
        news.UpdatedBy);

    public static IncidentResponse ToResponse(this IncidentRecord incident) => new(
        incident.Id,
        incident.Title,
        incident.Detail,
        incident.Category,
        incident.Latitude,
        incident.Longitude,
        incident.District,
        incident.TimeLabel,
        incident.Status,
        incident.Source,
        incident.ReporterName,
        incident.ReporterPhone,
        incident.LastUpdatedBy,
        incident.ImageUrls
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(IncidentPhotoAccess.Sign).ToArray(),
        incident.CreatedAt,
        incident.UpdatedAt,
        ReadCapture(incident).Address,
        (ReadCapture(incident).Photos ?? []).Select(photo => photo with { Url = IncidentPhotoAccess.Sign(photo.Url) }).ToArray(),
        incident.ToPoliceAcceptance(),
        SignSosCamera(ReadCapture(incident).SosCamera));

    public static SupportIncidentResponse ToSupportResponse(
        this IncidentRecord incident,
        IReadOnlyCollection<IotCallAttemptRecord>? callAttempts = null) => new(
        incident.Id,
        incident.Title,
        incident.Detail,
        incident.Category,
        incident.Latitude,
        incident.Longitude,
        ToSupportStatus(incident.Status),
        incident.ReporterName,
        incident.ReporterPhone,
        incident.ImageUrls
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(IncidentPhotoAccess.Sign).ToArray(),
        incident.CreatedAt,
        incident.District,
        ReadCapture(incident).Address,
        (ReadCapture(incident).Photos ?? []).Select(photo => photo with { Url = IncidentPhotoAccess.Sign(photo.Url) }).ToArray(),
        incident.UpdatedAt,
        incident.ToPoliceAcceptance(),
        incident.Source,
        ToIotAlert(incident, callAttempts),
        SignSosCamera(ReadCapture(incident).SosCamera));

    private static IotAlertResponse? ToIotAlert(IncidentRecord incident, IReadOnlyCollection<IotCallAttemptRecord>? callAttempts)
    {
        var iot = ReadCapture(incident).Iot;
        if (iot is null) return null;
        return new IotAlertResponse(iot.DeviceId, iot.DeviceName, iot.ContactName, iot.ContactPhone, iot.AiSummary, iot.AiAvailable,
            IotCallOutcomes.MaxAttempts,
            (callAttempts ?? []).OrderBy(item => item.CreatedAt)
                .Select(item => new IotCallAttemptResponse(item.Id, item.Outcome, item.Note, item.SupportName, item.CreatedAt))
                .ToArray());
    }

    public static IncidentAnalysisResponse ToResponse(this IncidentAssessment assessment) => new(
        assessment.Category,
        assessment.ShouldCallEmergency);

    public static AuditLogResponse ToResponse(this AuditLogRecord auditLog) => new(
        auditLog.Id,
        auditLog.Action,
        auditLog.EntityType,
        auditLog.EntityId,
        auditLog.ActorUsername,
        auditLog.ActorDisplayName,
        auditLog.ActorRole,
        auditLog.Summary,
        auditLog.Detail,
        auditLog.IpAddress,
        auditLog.CreatedAt);

    public static PoliceAcceptanceResponse? ToPoliceAcceptance(this IncidentRecord incident) =>
        incident.AcceptedPoliceId is Guid policeId ? new(policeId, incident.AcceptedPoliceName ?? "", incident.AcceptedPoliceUsername ?? "", incident.PoliceAcceptedAt) : null;

    private sealed record CaptureData(string? Address, CapturePhoto[]? Photos, IotCaptureInfo? Iot = null, SosIotCameraResponse? SosCamera = null);
    private static SosIotCameraResponse? SignSosCamera(SosIotCameraResponse? camera) =>
        camera is null ? null : camera with { LatestImageUrl = string.IsNullOrWhiteSpace(camera.LatestImageUrl) ? null : IncidentPhotoAccess.Sign(camera.LatestImageUrl) };
    private static CaptureData ReadCapture(IncidentRecord incident)
    {
        try { return JsonSerializer.Deserialize<CaptureData>(incident.CaptureMetadata ?? "{}", new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new(null, []); }
        catch (JsonException) { return new(null, []); }
    }

    private static string ToSupportStatus(string status) => status switch
    {
        "Moi tiep nhan" => "new",
        "Cho xac nhan" => "verifying",
        "Da xu ly" => "done",
        _ => "processing"
    };

}
