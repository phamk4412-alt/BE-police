using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;
namespace PoliceBackend.Controllers;

public static class PoliceAcceptanceController
{
    public static async Task<IResult> AcceptAsync(Guid id, HttpContext context, IncidentDbContext db,
        AuthService auth, IHubContext<IncidentHub> hub, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var accountId = auth.GetAccountId(context.User);
        if (accountId is null) return Results.Unauthorized();
        // Identity is read from the authenticated account, never from a posted name/ID.
        var account = await db.AccountProfiles.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null) return Results.Unauthorized();
        if (await db.Incidents.AnyAsync(i => i.Id == id && i.Source == IotController.SourcePending, ct))
            return Results.NotFound(new { message = "Không tìm thấy báo cáo." });
        var won = await PoliceAcceptanceService.TryAcceptAsync(db, id, account.Id, account.DisplayName, account.Email, DateTimeOffset.UtcNow, ct);
        var incident = await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (incident is null) return Results.NotFound(new { message = "Không tìm thấy báo cáo." });
        if (!won && incident.AcceptedPoliceId != account.Id)
            return Results.Conflict(new { message = "Báo cáo đã được Police khác tiếp nhận.", incident = incident.ToResponse() });
        if (won)
        {
            try
            {
                await hub.Clients.Groups("incident-staff", "incident-owner:" + incident.ReporterPhone)
                    .SendAsync("IncidentUpdated", incident.ToResponse(), CancellationToken.None);
                await hub.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, CancellationToken.None);
            }
            catch (Exception error)
            {
                loggerFactory.CreateLogger("PoliceAcceptance").LogWarning(error, "Acceptance saved for {IncidentId}; realtime clients will recover from REST.", id);
            }
        }
        return Results.Ok(incident.ToResponse());
    }
}
