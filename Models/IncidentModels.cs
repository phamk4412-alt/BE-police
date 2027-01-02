using System.Text.Json.Serialization;

namespace PoliceBackend.Models;

public sealed class IncidentRecord
{
    public Guid Id { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string PublicReviewStatus { get; set; } = "pending";
    public Guid PublicationVersion { get; set; }
    public string? PublicDescription { get; set; }
    public Guid? ReviewedById { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewReason { get; set; }
    public Guid? AcceptedPoliceId { get; set; }
    public string? AcceptedPoliceName { get; set; }
    public string? AcceptedPoliceUsername { get; set; }
    public DateTimeOffset? PoliceAcceptedAt { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string Category { get; set; } = "Chua xac dinh";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string District { get; set; } = string.Empty;
    public string TimeLabel { get; set; } = string.Empty;
    public string Status { get; set; } = "Moi tiep nhan";
    public string Source { get; set; } = "user";
    public string ReporterName { get; set; } = string.Empty;
    public string ReporterPhone { get; set; } = string.Empty;
    public string LastUpdatedBy { get; set; } = string.Empty;
    public string ImageUrls { get; set; } = string.Empty;
    public string? CaptureMetadata { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CreateIncidentRequest
{
    public string Title { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? Category { get; set; }
    public string? CustomCategory { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public List<IFormFile> Images { get; set; } = [];
    public string? Address { get; set; }
    public string? PhotoMetadata { get; set; }
    public Guid? SubmissionId { get; set; }
    // Chi la tham so form, khong luu cot rieng: "shake" => Source = IncidentSources.SosShake.
    public string? Emergency { get; set; }
}

// Tai su dung cot Source (nvarchar(32)) de danh dau bao cao khan cap, khong doi schema.
public static class IncidentSources
{
    public const string SosShake = "sos_shake";
    public static readonly TimeSpan SosAlertWindow = TimeSpan.FromMinutes(30);
}

// Thong tin Camera IoT gan nhat duoc gan kem SOS lac dien thoai (luu trong CaptureMetadata, khong doi schema DB).
// Luu y: chi kich hoat/chia se thong tin & hinh anh Camera IoT, chua lam phan loa.
public sealed record SosIotCameraResponse(
    [property: JsonPropertyName("deviceId")] Guid DeviceId,
    [property: JsonPropertyName("deviceName")] string DeviceName,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("latitude")] double Latitude,
    [property: JsonPropertyName("longitude")] double Longitude,
    [property: JsonPropertyName("distanceKm")] double DistanceKm,
    [property: JsonPropertyName("isActive")] bool IsActive,
    [property: JsonPropertyName("lastSeenAt")] DateTimeOffset? LastSeenAt,
    [property: JsonPropertyName("latestImageUrl")] string? LatestImageUrl = null);

// Assignment: "nearest" = canh sat nay gan nhat; "broadcast" = chua co vi tri canh sat nao / da mo rong.
public sealed record PoliceSosAlertResponse(
    IncidentResponse Incident,
    double? DistanceKm,
    string Assignment,
    SosIotCameraResponse? IotCamera = null,
    [property: JsonPropertyName("dispatchPhase")] string? DispatchPhase = null,
    [property: JsonPropertyName("isPriorityForMe")] bool? IsPriorityForMe = null,
    [property: JsonPropertyName("priorityExpiresAt")] DateTimeOffset? PriorityExpiresAt = null,
    [property: JsonPropertyName("dispatchWindowExpiresAt")] DateTimeOffset? DispatchWindowExpiresAt = null,
    [property: JsonPropertyName("serverNow")] DateTimeOffset? ServerNow = null,
    [property: JsonPropertyName("declinedByMe")] bool? DeclinedByMe = null);

public sealed record DeclinePriorityResponse(
    [property: JsonPropertyName("incidentId")] Guid IncidentId,
    [property: JsonPropertyName("dispatchPhase")] string DispatchPhase,
    [property: JsonPropertyName("isPriorityForMe")] bool IsPriorityForMe,
    [property: JsonPropertyName("priorityExpiresAt")] DateTimeOffset? PriorityExpiresAt,
    [property: JsonPropertyName("dispatchWindowExpiresAt")] DateTimeOffset? DispatchWindowExpiresAt,
    [property: JsonPropertyName("serverNow")] DateTimeOffset ServerNow,
    [property: JsonPropertyName("declinedByMe")] bool DeclinedByMe,
    [property: JsonPropertyName("message")] string Message);

public sealed record CapturePhotoInput(DateTimeOffset? CapturedAt, double? Latitude, double? Longitude);
public sealed record CapturePhoto(
    string Url, string? CapturedAt, string? TimeSource, double? Latitude, double? Longitude, string? LocationSource);

public sealed record UpdateIncidentStatusRequest(string Status);

public sealed record AnalyzeIncidentRequest(string? Title, string? Detail);

public sealed record IncidentQueryParameters(
    string? Search,
    string? Status,
    string? Source,
    string? District,
    DateTimeOffset? From,
    DateTimeOffset? To,
    string? Sort);

public sealed record IncidentResponse(
    Guid Id,
    string Title,
    string Detail,
    string Category,
    double Latitude,
    double Longitude,
    string District,
    string TimeLabel,
    string Status,
    string Source,
    string ReporterName,
    string ReporterPhone,
    string LastUpdatedBy,
    IReadOnlyCollection<string> ImageUrls,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? Address = null,
    IReadOnlyCollection<CapturePhoto>? Photos = null,
    PoliceAcceptanceResponse? PoliceAcceptance = null,
    SosIotCameraResponse? SosCamera = null,
    [property: JsonPropertyName("dispatchPhase")] string? DispatchPhase = null,
    [property: JsonPropertyName("isPriorityForMe")] bool? IsPriorityForMe = null,
    [property: JsonPropertyName("priorityExpiresAt")] DateTimeOffset? PriorityExpiresAt = null,
    [property: JsonPropertyName("dispatchWindowExpiresAt")] DateTimeOffset? DispatchWindowExpiresAt = null,
    [property: JsonPropertyName("serverNow")] DateTimeOffset? ServerNow = null,
    [property: JsonPropertyName("declinedByMe")] bool? DeclinedByMe = null);

public sealed record SupportIncidentResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("detail")] string Detail,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("latitude")] double Latitude,
    [property: JsonPropertyName("longitude")] double Longitude,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reporterName")] string ReporterName,
    [property: JsonPropertyName("phone")] string Phone,
    [property: JsonPropertyName("imageUrls")] IReadOnlyCollection<string> ImageUrls,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("location")] string Location,
    [property: JsonPropertyName("address")] string? Address,
    [property: JsonPropertyName("photos")] IReadOnlyCollection<CapturePhoto> Photos,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt,
    [property: JsonPropertyName("policeAcceptance")] PoliceAcceptanceResponse? PoliceAcceptance = null,
    [property: JsonPropertyName("source")] string? Source = null,
    [property: JsonPropertyName("iot")] IotAlertResponse? Iot = null,
    [property: JsonPropertyName("sosCamera")] SosIotCameraResponse? SosCamera = null,
    [property: JsonPropertyName("activeDispatchCount")] int ActiveDispatchCount = 0,
    [property: JsonPropertyName("verificationStatus")] string? VerificationStatus = null);

public sealed record PoliceAcceptanceResponse(Guid PoliceId, string Name, string Username, DateTimeOffset? AcceptedAt, string Status = "accepted");

public sealed record SupportIncidentStatusUpdateRequest(
    [property: JsonPropertyName("status")] string Status);

public sealed record IncidentAnalysisResponse(
    string Category,
    bool ShouldCallEmergency);

public sealed record IncidentAssessment(
    string Category,
    bool ShouldCallEmergency);

public sealed record IncidentProfile(
    string Label,
    string Category,
    int BaseScore,
    params string[] Keywords);

public sealed record CreateIncidentResult(
    string Message,
    IncidentAnalysisResponse Analysis,
    IncidentResponse Incident);

public sealed record UpdateIncidentStatusResult(
    string Message,
    IncidentResponse Incident);

public sealed record LocationResolutionRequest(string Location);

public sealed record LocationResolutionResponse(
    double Latitude,
    double Longitude,
    string District,
    bool IsWithinCoverage);

public sealed record NearbyAlertResponse(
    Guid Id,
    string Title,
    string Category,
    string Status,
    string District,
    double Latitude,
    double Longitude,
    double DistanceKm,
    DateTimeOffset CreatedAt);

public sealed record HotspotResponse(
    string District,
    int OpenIncidentCount,
    string RecommendedAction);

public sealed record PatrolVehicleResponse(
    string UnitCode,
    string District,
    string Status,
    int AssignedIncidentCount,
    int PriorityScore,
    string RecommendedFocus);

public sealed record DispatchQueueItemResponse(
    Guid IncidentId,
    string Title,
    string Status,
    string District,
    string ReporterName,
    DateTimeOffset CreatedAt,
    string RecommendedAction);

public sealed record SupportCenterOverviewResponse(
    int PendingCalls,
    int ActiveDispatches,
    int ActiveIncidentCount,
    IReadOnlyCollection<HotspotResponse> Hotspots);

public sealed record MetricCountResponse(string Key, int Count);

public sealed record AdminStatisticsResponse(
    int TotalIncidents,
    int OpenIncidents,
    int ResolvedIncidents,
    IReadOnlyCollection<MetricCountResponse> ByStatus,
    IReadOnlyCollection<MetricCountResponse> ByDistrict,
    int AuditLogCount);

public sealed record PoliceLocationRequest(
    double Latitude,
    double Longitude,
    string? ShiftId,
    string? Status,
    string? Username,
    string? DisplayName);

public sealed record PoliceLocationResponse(
    string Username,
    string DisplayName,
    string Role,
    double Latitude,
    double Longitude,
    string District,
    string? ShiftId,
    string Status,
    DateTimeOffset UpdatedAt);

public sealed record EndPoliceShiftRequest(string? Username);
