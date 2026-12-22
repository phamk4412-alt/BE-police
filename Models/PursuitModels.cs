using System.Text.Json.Serialization;

namespace PoliceBackend.Models;

// He thong truy bat nhanh: danh sach truy na, vu truy bat, tin bao nhin thay tu nguoi dan,
// lenh dieu phoi don vi canh sat va camera giao thong cong khai.

public static class PursuitStatuses
{
    public const string Active = "active";
    public const string Closed = "closed";

    public const string SightingPending = "pending";
    public const string SightingConfirmed = "confirmed";
    public const string SightingRejected = "rejected";

    public const string DispatchAssigned = "assigned";
    public const string DispatchEnRoute = "en_route";
    public const string DispatchArrived = "arrived";
    public const string DispatchCancelled = "cancelled";

    public static bool IsDispatchStatus(string? value) =>
        value is DispatchAssigned or DispatchEnRoute or DispatchArrived or DispatchCancelled;

    public static bool IsDangerLevel(string? value) => value is "thuong" or "nguy_hiem" or "dac_biet";
}

public sealed class WantedPersonRecord
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public int? BirthYear { get; set; }
    public string Gender { get; set; } = string.Empty;
    public string Crime { get; set; } = string.Empty;
    public string DangerLevel { get; set; } = "thuong";
    public string Features { get; set; } = string.Empty;
    public string LastKnownArea { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public string SourceNote { get; set; } = string.Empty;
    public bool IsSample { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class PursuitCaseRecord
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid? WantedPersonId { get; set; }
    public string Status { get; set; } = PursuitStatuses.Active;
    public string CreatedBy { get; set; } = string.Empty;
    public double? LastLatitude { get; set; }
    public double? LastLongitude { get; set; }
    public double? LastHeading { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public sealed class PursuitSightingRecord
{
    public Guid Id { get; set; }
    public Guid? CaseId { get; set; }
    public Guid? WantedPersonId { get; set; }
    public string ReporterUsername { get; set; } = string.Empty;
    public string ReporterName { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    public double? HeadingDegrees { get; set; }
    public string Direction { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public string Mode { get; set; } = "photo";
    public string Status { get; set; } = PursuitStatuses.SightingPending;
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PursuitDispatchRecord
{
    public Guid Id { get; set; }
    public Guid CaseId { get; set; }
    public string PoliceUsername { get; set; } = string.Empty;
    public string PoliceName { get; set; } = string.Empty;
    public double TargetLatitude { get; set; }
    public double TargetLongitude { get; set; }
    public string Note { get; set; } = string.Empty;
    public string Status { get; set; } = PursuitStatuses.DispatchAssigned;
    public string AssignedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TrafficCameraRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? SnapshotUrl { get; set; }
    public string? PageUrl { get; set; }
    public int RefreshSeconds { get; set; } = 10;
    public string Source { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record WantedPersonRequest(
    string? FullName, string? Alias, int? BirthYear, string? Gender, string? Crime, string? DangerLevel,
    string? Features, string? LastKnownArea, string? PhotoUrl, string? SourceNote, bool? IsSample, bool? IsActive);

public sealed record PursuitCaseRequest(string? Title, string? Description, Guid? WantedPersonId);

public sealed record PursuitCaseUpdateRequest(string? Status, string? Title, string? Description);

public sealed record SightingReviewRequest(
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("caseId")] Guid? CaseId);

public sealed record DispatchRequest(
    string? PoliceUsername, string? PoliceName, double? TargetLatitude, double? TargetLongitude, string? Note);

public sealed record DispatchStatusRequest([property: JsonPropertyName("status")] string? Status);

public sealed record TrafficCameraRequest(
    string? Name, double Latitude, double Longitude, string? SnapshotUrl, string? PageUrl,
    int? RefreshSeconds, string? Source, bool? IsActive);

public sealed record PursuitSightingResponse(
    Guid Id, Guid? CaseId, Guid? WantedPersonId, string ReporterName, double Latitude, double Longitude,
    double? AccuracyMeters, double? HeadingDegrees, string Direction, string Note, string? PhotoUrl,
    string Mode, string Status, string? ReviewedBy, DateTimeOffset? ReviewedAt, DateTimeOffset CreatedAt);

public sealed record PursuitDispatchResponse(
    Guid Id, Guid CaseId, string CaseTitle, string PoliceUsername, string PoliceName, double TargetLatitude,
    double TargetLongitude, string Note, string Status, string AssignedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record PursuitCaseResponse(
    Guid Id, string Title, string Description, Guid? WantedPersonId, WantedPersonRecord? WantedPerson,
    string Status, string CreatedBy, double? LastLatitude, double? LastLongitude, double? LastHeading,
    DateTimeOffset? LastSeenAt, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt,
    IReadOnlyList<PursuitSightingResponse> Sightings, IReadOnlyList<PursuitDispatchResponse> Dispatches);

// Ban cong khai cho nguoi dan: chi cac diem da duoc can bo xac nhan, khong co ten nguoi bao.
public sealed record PublicPursuitResponse(
    Guid Id, string Title, string Description, WantedPersonRecord? WantedPerson, double? LastLatitude,
    double? LastLongitude, double? LastHeading, DateTimeOffset? LastSeenAt,
    IReadOnlyList<PublicPursuitPoint> Path);

public sealed record PublicPursuitPoint(double Latitude, double Longitude, double? HeadingDegrees, string Direction, DateTimeOffset CreatedAt);
