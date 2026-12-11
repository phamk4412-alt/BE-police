using System.Text.Json.Serialization;

namespace PoliceBackend.Models;

// Camera IoT (ESP32-S3 + radar) duoc Admin dang ky. Thiet bi gui anh bang khoa rieng,
// backend chi luu ma bam SHA-256 cua khoa.
public sealed class IotDeviceRecord
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string Address { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string ContactPhone { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastSeenAt { get; set; }
    public string? LastResult { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// Moi lan Ho tro goi dien xac nhan mot canh bao IoT.
public sealed class IotCallAttemptRecord
{
    public Guid Id { get; set; }
    public Guid IncidentId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string SupportName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public static class IotCallOutcomes
{
    public const string NoAnswer = "no_answer";
    public const string Safe = "safe";
    public const string Danger = "danger";
    public const int MaxAttempts = 3;

    public static bool IsValid(string? outcome) => outcome is NoAnswer or Safe or Danger;
}

public sealed record IotDeviceRequest(
    string? Name,
    double Latitude,
    double Longitude,
    string? Address,
    string? ContactName,
    string? ContactPhone,
    bool? IsActive);

public sealed record IotDeviceResponse(
    Guid Id,
    string Name,
    double Latitude,
    double Longitude,
    string Address,
    string ContactName,
    string ContactPhone,
    bool IsActive,
    DateTimeOffset? LastSeenAt,
    string? LastResult,
    DateTimeOffset CreatedAt,
    string? DeviceKey = null);

public sealed record IotCallAttemptRequest(
    [property: JsonPropertyName("outcome")] string? Outcome,
    [property: JsonPropertyName("note")] string? Note);

public sealed record IotCallAttemptResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("note")] string Note,
    [property: JsonPropertyName("supportName")] string SupportName,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt);

// Thong tin IoT luu trong CaptureMetadata cua bao cao (khong can them cot vao bang Incidents).
public sealed record IotCaptureInfo(
    Guid DeviceId,
    string DeviceName,
    string ContactName,
    string ContactPhone,
    string AiSummary,
    bool AiAvailable);

public sealed record IotAlertResponse(
    [property: JsonPropertyName("deviceId")] Guid DeviceId,
    [property: JsonPropertyName("deviceName")] string DeviceName,
    [property: JsonPropertyName("contactName")] string ContactName,
    [property: JsonPropertyName("contactPhone")] string ContactPhone,
    [property: JsonPropertyName("aiSummary")] string AiSummary,
    [property: JsonPropertyName("aiAvailable")] bool AiAvailable,
    [property: JsonPropertyName("maxAttempts")] int MaxAttempts,
    [property: JsonPropertyName("callAttempts")] IReadOnlyCollection<IotCallAttemptResponse> CallAttempts);

// Ket qua tra ve cho ESP32. action: "ignore" (an toan), "confirm" (chup them 1 anh de kiem tra lai),
// "alerted" (da bao Ho tro), "cooldown" (vua gui, doi them).
public sealed record IotMotionResult(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("dangerous")] bool Dangerous,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("eventId")] Guid? EventId = null,
    [property: JsonPropertyName("incidentId")] Guid? IncidentId = null,
    [property: JsonPropertyName("retryAfterSeconds")] int? RetryAfterSeconds = null);

public sealed record IotDangerAssessment(bool Dangerous, string Summary, bool AiAvailable);
