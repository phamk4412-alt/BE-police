using System.Text.Json.Serialization;

namespace PoliceBackend.Models;

public static class SupportVerificationStatuses
{
    public const string Unverified = "unverified";
    public const string VerifiedReal = "verified_real";
    public const string FakeSpam = "fake_spam";

    public static bool IsValid(string? value) => value is Unverified or VerifiedReal or FakeSpam;
}

public static class SupportDispatchOrderTypes
{
    public const string Primary = "primary";
    public const string Reinforcement = "reinforcement";

    public static bool IsValid(string? value) => value is Primary or Reinforcement;
}

public static class SupportDispatchOrderStatuses
{
    public const string Dispatched = "dispatched";
    public const string Cancelled = "cancelled";
}

public sealed record SupportVerificationState(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("note")] string Note,
    [property: JsonPropertyName("verifiedByName")] string? VerifiedByName,
    [property: JsonPropertyName("verifiedByUsername")] string? VerifiedByUsername,
    [property: JsonPropertyName("verifiedAt")] DateTimeOffset? VerifiedAt);

public sealed record SupportDispatchOrder(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("incidentId")] Guid IncidentId,
    [property: JsonPropertyName("policeAccountId")] Guid PoliceAccountId,
    [property: JsonPropertyName("policeUsername")] string PoliceUsername,
    [property: JsonPropertyName("policeDisplayName")] string PoliceDisplayName,
    [property: JsonPropertyName("orderType")] string OrderType,
    [property: JsonPropertyName("note")] string Note,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("createdByName")] string CreatedByName,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("cancelledByName")] string? CancelledByName = null,
    [property: JsonPropertyName("cancelledAt")] DateTimeOffset? CancelledAt = null,
    [property: JsonPropertyName("cancelReason")] string? CancelReason = null);

public sealed record DispatchIncidentSummary(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("latitude")] double Latitude,
    [property: JsonPropertyName("longitude")] double Longitude,
    [property: JsonPropertyName("district")] string District,
    [property: JsonPropertyName("address")] string? Address,
    [property: JsonPropertyName("acceptedPoliceId")] Guid? AcceptedPoliceId,
    [property: JsonPropertyName("acceptedPoliceName")] string? AcceptedPoliceName,
    [property: JsonPropertyName("acceptedPoliceUsername")] string? AcceptedPoliceUsername,
    [property: JsonPropertyName("policeAcceptedAt")] DateTimeOffset? PoliceAcceptedAt);

public sealed record DispatchAvailableOfficer(
    [property: JsonPropertyName("policeAccountId")] Guid PoliceAccountId,
    [property: JsonPropertyName("policeUsername")] string PoliceUsername,
    [property: JsonPropertyName("policeDisplayName")] string PoliceDisplayName,
    [property: JsonPropertyName("shiftStatus")] string ShiftStatus,
    [property: JsonPropertyName("activeShiftLabel")] string ActiveShiftLabel,
    [property: JsonPropertyName("hasLiveGps")] bool HasLiveGps,
    [property: JsonPropertyName("latitude")] double? Latitude,
    [property: JsonPropertyName("longitude")] double? Longitude,
    [property: JsonPropertyName("distanceKm")] double? DistanceKm,
    [property: JsonPropertyName("isAcceptedOfficer")] bool IsAcceptedOfficer,
    [property: JsonPropertyName("hasActiveOrder")] bool HasActiveOrder);

public sealed record SupportDispatchContextResponse(
    [property: JsonPropertyName("incident")] DispatchIncidentSummary Incident,
    [property: JsonPropertyName("verification")] SupportVerificationState Verification,
    [property: JsonPropertyName("orders")] IReadOnlyCollection<SupportDispatchOrder> Orders,
    [property: JsonPropertyName("availableOfficers")] IReadOnlyCollection<DispatchAvailableOfficer> AvailableOfficers,
    [property: JsonPropertyName("suggestedOrderType")] string SuggestedOrderType,
    [property: JsonPropertyName("serverNow")] DateTimeOffset ServerNow);

public sealed record CreateDispatchOrderRequest(
    [property: JsonPropertyName("policeAccountId")] Guid PoliceAccountId,
    [property: JsonPropertyName("orderType")] string? OrderType = null,
    [property: JsonPropertyName("note")] string? Note = null);

public sealed record CancelDispatchOrderRequest(
    [property: JsonPropertyName("reason")] string? Reason = null);

public sealed record UpdateVerificationRequest(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("note")] string? Note = null,
    [property: JsonPropertyName("cancelActiveOrders")] bool? CancelActiveOrders = null);

public sealed record DispatchOrderMutationResponse(
    [property: JsonPropertyName("order")] SupportDispatchOrder Order,
    [property: JsonPropertyName("orders")] IReadOnlyCollection<SupportDispatchOrder> Orders,
    [property: JsonPropertyName("activeDispatchCount")] int ActiveDispatchCount,
    [property: JsonPropertyName("message")] string Message);

public sealed record UpdateVerificationResponse(
    [property: JsonPropertyName("verification")] SupportVerificationState Verification,
    [property: JsonPropertyName("orders")] IReadOnlyCollection<SupportDispatchOrder> Orders,
    [property: JsonPropertyName("cancelledOrders")] IReadOnlyCollection<SupportDispatchOrder> CancelledOrders,
    [property: JsonPropertyName("activeDispatchCount")] int ActiveDispatchCount,
    [property: JsonPropertyName("message")] string Message);
