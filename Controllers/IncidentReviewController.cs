using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;
namespace PoliceBackend.Controllers;
public static class IncidentReviewController
{
    public static async Task<IResult> ListAsync(HttpContext context, IncidentDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var incidents = await db.Incidents.AsNoTracking().Where(i => IncidentReviewService.CompletedStatuses.Contains(i.Status)).ToListAsync(ct);
        var ids = incidents.Select(i => i.Id).ToArray();
        var history = await db.IncidentReviews.AsNoTracking().Where(i => ids.Contains(i.IncidentId)).ToListAsync(ct);
        return Results.Ok(incidents.OrderByDescending(i => i.CompletedAt ?? i.CreatedAt)
            .Select(i => IncidentReviewService.Map(i, history.Where(h => h.IncidentId == i.Id).OrderByDescending(h => h.ReviewedAt).ToArray())));
    }
    public static async Task<IResult> DecideAsync(Guid id, ReviewIncidentRequest request, HttpContext context, IncidentDbContext db,
        AuthService auth, IHubContext<IncidentHub> hub, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var accountId = auth.GetAccountId(context.User);
        var account = accountId.HasValue ? await db.AccountProfiles.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId.Value, ct) : null;
        if (account is null) return Results.Unauthorized();
        var result = await IncidentReviewService.DecideAsync(db, id, request, account.Id, account.DisplayName, ct);
        if (result.Status != 200) return Results.Json(new { message = result.Error }, statusCode: result.Status);
        try
        {
            await hub.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { id }, CancellationToken.None);
            // This is an invalidation only. Private records are never broadcast to citizens.
            await hub.Clients.All.SendAsync("PublicIncidentsChanged", CancellationToken.None);
        }
        catch (Exception error) { loggerFactory.CreateLogger("IncidentReview").LogWarning(error, "Review persisted; clients will reload from REST."); }
        return Results.Ok(result.Item);
    }
    public static async Task<IResult> PublicAsync(HttpContext context, IncidentDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var records = await db.Incidents.AsNoTracking().Where(i => i.PublicReviewStatus == "published" &&
            IncidentReviewService.CompletedStatuses.Contains(i.Status)).ToListAsync(ct);
        return Results.Ok(records.Where(i => double.IsFinite(i.Latitude) && double.IsFinite(i.Longitude) &&
            Math.Abs(i.Latitude) <= 90 && Math.Abs(i.Longitude) <= 180 && !(i.Latitude == 0 && i.Longitude == 0))
            .Select(i => new PublicIncidentResponse(i.Id, i.Category, i.District, i.PublicDescription ?? "", i.Latitude, i.Longitude, i.CompletedAt, i.ReviewedAt)));
    }
}
