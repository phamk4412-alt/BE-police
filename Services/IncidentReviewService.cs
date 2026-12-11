using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using PoliceBackend.Database;
using PoliceBackend.Models;

namespace PoliceBackend.Services;
public static class IncidentReviewService
{
    public static bool IsCompleted(string status) => status is "Da xu ly" or "done" or "completed" or "resolved" or "Hoàn thành" or "Đã xử lý" or "Đã hoàn thành";
    public static readonly string[] CompletedStatuses = ["Da xu ly", "done", "completed", "resolved", "Hoàn thành", "Đã xử lý", "Đã hoàn thành"];
    private static readonly SemaphoreSlim MemoryGate = new(1, 1);
    public static ReviewIncidentResponse Map(IncidentRecord incident, IReadOnlyCollection<IncidentReviewRecord> history) => new(
        incident.ToResponse(), incident.PublicReviewStatus, incident.PublicationVersion, incident.CompletedAt,
        incident.PublicDescription, incident.ReviewedById, incident.ReviewedByName, incident.ReviewedAt, incident.ReviewReason, history);
    public static bool ContainsPrivateData(string text, IncidentRecord incident)
    {
        if (Regex.IsMatch(text, @"[\w.+-]+@[\w.-]+\.[a-zA-Z]{2,}|(?:\+?\d[\s.()-]*){9,}")) return true;
        return new[] { incident.ReporterName, incident.ReporterPhone, incident.AcceptedPoliceName, incident.AcceptedPoliceUsername }
            .Any(value => !string.IsNullOrWhiteSpace(value) && value.Length >= 3 && text.Contains(value, StringComparison.OrdinalIgnoreCase));
    }
    public static async Task<(int Status, string? Error, ReviewIncidentResponse? Item)> DecideAsync(
        IncidentDbContext db, Guid id, ReviewIncidentRequest request, Guid reviewerId, string reviewerName, CancellationToken ct)
    {
        var memory = db.Database.IsInMemory();
        if (memory) await MemoryGate.WaitAsync(ct);
        try
        {
            var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == id, ct);
            if (incident is null) return (404, "Không tìm thấy vụ việc.", null);
            if (!IsCompleted(incident.Status)) return (409, "Chỉ kiểm duyệt vụ việc đã hoàn thành.", null);
            if (incident.PublicationVersion != request.Version) return (409, "Hồ sơ đã thay đổi. Hãy tải lại trước khi duyệt.", null);
            if (request.Decision is not ("published" or "rejected")) return (400, "Quyết định không hợp lệ.", null);
            var description = request.PublicDescription?.Trim(); var reason = request.Reason?.Trim();
            if (description?.Length > 1000 || reason?.Length > 1000) return (400, "Nội dung không được vượt quá 1000 ký tự.", null);
            if (request.Decision == "published")
            {
                if (string.IsNullOrWhiteSpace(description) || !request.PrivacyConfirmed) return (400, "Cần mô tả công khai riêng và xác nhận kiểm tra thông tin cá nhân.", null);
                if (ContainsPrivateData($"{description} {incident.Category} {incident.District}", incident)) return (400, "Bản công khai còn chứa thông tin cá nhân hoặc liên hệ. Hãy biên tập lại.", null);
            }
            incident.PublicReviewStatus = request.Decision;
            incident.PublicationVersion = Guid.NewGuid();
            incident.PublicDescription = request.Decision == "published" ? description : null;
            incident.ReviewReason = request.Decision == "rejected" ? reason : null;
            incident.ReviewedById = reviewerId; incident.ReviewedByName = reviewerName; incident.ReviewedAt = DateTimeOffset.UtcNow;
            var entry = new IncidentReviewRecord { Id = Guid.NewGuid(), IncidentId = id, Version = incident.PublicationVersion,
                Decision = request.Decision, ReviewerId = reviewerId, ReviewerName = reviewerName, ReviewedAt = incident.ReviewedAt.Value,
                PublicDescription = incident.PublicDescription, Reason = incident.ReviewReason };
            db.IncidentReviews.Add(entry);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return (409, "Hồ sơ vừa được thay đổi bởi yêu cầu khác. Hãy tải lại.", null); }
            var history = await db.IncidentReviews.AsNoTracking().Where(i => i.IncidentId == id).ToListAsync(ct);
            return (200, null, Map(incident, history.OrderByDescending(i => i.ReviewedAt).ToArray()));
        }
        finally { if (memory) MemoryGate.Release(); }
    }
    public static void ApplyProcessingTransition(IncidentRecord incident, string status, DateTimeOffset now)
    {
        var wasCompleted = IsCompleted(incident.Status); var completed = IsCompleted(status);
        if (wasCompleted != completed)
        {
            incident.CompletedAt = completed ? now : null;
            incident.PublicReviewStatus = "pending"; incident.PublicDescription = null;
            incident.PublicationVersion = Guid.NewGuid(); incident.ReviewedAt = null;
            incident.ReviewedById = null; incident.ReviewedByName = null; incident.ReviewReason = null;
        }
        incident.Status = status;
    }
}
