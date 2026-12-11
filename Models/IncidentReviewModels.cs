namespace PoliceBackend.Models;
public sealed class IncidentReviewRecord
{
    public Guid Id { get; set; }
    public Guid IncidentId { get; set; }
    public Guid Version { get; set; }
    public string Decision { get; set; } = "";
    public Guid ReviewerId { get; set; }
    public string ReviewerName { get; set; } = "";
    public DateTimeOffset ReviewedAt { get; set; }
    public string? PublicDescription { get; set; }
    public string? Reason { get; set; }
}
public sealed record ReviewIncidentRequest(Guid Version, string Decision, string? PublicDescription, string? Reason, bool PrivacyConfirmed);
public sealed record ReviewIncidentResponse(IncidentResponse Incident, string ReviewStatus, Guid Version, DateTimeOffset? CompletedAt,
    string? PublicDescription, Guid? ReviewerId, string? ReviewerName, DateTimeOffset? ReviewedAt, string? Reason,
    IReadOnlyCollection<IncidentReviewRecord> History);
// Deliberately excludes title/detail, accounts, contact data, private photos and moderation reasons.
public sealed record PublicIncidentResponse(Guid Id, string Category, string District, string Description,
    double Latitude, double Longitude, DateTimeOffset? CompletedAt, DateTimeOffset? PublishedAt);
