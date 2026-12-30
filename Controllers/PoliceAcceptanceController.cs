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
        AuthService auth, IncidentPriorityDispatchService priorityDispatch, IHubContext<IncidentHub> hub, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var accountId = auth.GetAccountId(context.User);
        if (accountId is null) return Results.Unauthorized();
        // Identity is read from the authenticated account, never from a posted name/ID.
        var account = await db.AccountProfiles.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null) return Results.Unauthorized();
        if (await db.Incidents.AnyAsync(i => i.Id == id && i.Source == IotController.SourcePending, ct))
            return Results.NotFound(new { message = "Không tìm thấy báo cáo." });

        var (canAccept, blockMessage) = priorityDispatch.CanPoliceAcceptIncident(id, account.Id);
        if (!canAccept)
            return Results.Conflict(new { message = blockMessage });

        var won = await PoliceAcceptanceService.TryAcceptAsync(db, id, account.Id, account.DisplayName, account.Email, DateTimeOffset.UtcNow, ct);
        var incident = await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (incident is null) return Results.NotFound(new { message = "Không tìm thấy báo cáo." });
        if (!won && incident.AcceptedPoliceId != account.Id)
            return Results.Conflict(new { message = "Báo cáo đã được Police khác tiếp nhận.", incident = incident.ToResponse() });
        if (won)
        {
            priorityDispatch.MarkAccepted(id, account.Id, account.DisplayName);
            try
            {
                await hub.Clients.Groups("incident-staff", "incident-owner:" + incident.ReporterPhone)
                    .SendAsync("IncidentUpdated", incident.ToResponse(), CancellationToken.None);
                await hub.Clients.Group(IncidentHub.PoliceAllGroup).SendAsync("PriorityDispatchClosed", new
                {
                    incidentId = incident.Id,
                    phase = PriorityDispatchPhases.Accepted,
                    acceptedByPoliceId = account.Id,
                    acceptedByName = account.DisplayName,
                    serverNow = DateTimeOffset.UtcNow,
                }, CancellationToken.None);
                await hub.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, CancellationToken.None);
            }
            catch (Exception error)
            {
                loggerFactory.CreateLogger("PoliceAcceptance").LogWarning(error, "Acceptance saved for {IncidentId}; realtime clients will recover from REST.", id);
            }
        }
        return Results.Ok(incident.ToResponse());
    }

    public static async Task<IResult> DeclinePriorityAsync(Guid id, HttpContext context, IncidentDbContext db,
        AuthService auth, IncidentPriorityDispatchService priorityDispatch, IHubContext<IncidentHub> hub, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var accountId = auth.GetAccountId(context.User);
        if (accountId is null) return Results.Unauthorized();
        var account = await db.AccountProfiles.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null) return Results.Unauthorized();

        var incident = await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct);
        if (incident is null || incident.Source == IotController.SourcePending)
            return Results.NotFound(new { message = "Không tìm thấy báo cáo trong hàng chờ." });
        if (IncidentReviewService.IsCompleted(incident.Status))
            return Results.NotFound(new { message = "Vụ việc đã hoàn thành, không còn trong hàng chờ nhận." });
        if (incident.AcceptedPoliceId.HasValue)
        {
            priorityDispatch.MarkAccepted(id, incident.AcceptedPoliceId.Value, incident.AcceptedPoliceName ?? "");
            return Results.Conflict(new { message = "Vụ việc đã được cán bộ Công an tiếp nhận." });
        }

        var result = priorityDispatch.TryDeclinePriority(id, account.Id);
        return result.Outcome switch
        {
            DeclinePriorityOutcome.NotFound => Results.NotFound(new { message = "Vụ việc không nằm trong phiên ưu tiên." }),
            DeclinePriorityOutcome.AlreadyAccepted => Results.Conflict(new { message = "Vụ việc đã được cán bộ Công an tiếp nhận." }),
            DeclinePriorityOutcome.Forbidden => Results.Json(
                new { message = "Chỉ cán bộ Công an được ưu tiên gần nhất mới có quyền từ chối lượt ưu tiên này." },
                statusCode: StatusCodes.Status403Forbidden),
            DeclinePriorityOutcome.AlreadyExpanded => Results.Conflict(
                new { message = "Thời gian ưu tiên đã kết thúc hoặc vụ việc đã được mở rộng cho khu vực lân cận." }),
            DeclinePriorityOutcome.Success => await BroadcastDeclinedAndReturnAsync(id, result, hub, loggerFactory),
            _ => Results.Conflict(new { message = "Không thể từ chối lượt ưu tiên." }),
        };
    }

    private static async Task<IResult> BroadcastDeclinedAndReturnAsync(
        Guid id,
        DeclinePriorityResult result,
        IHubContext<IncidentHub> hub,
        ILoggerFactory loggerFactory)
    {
        if (result.ExpansionEvent is { } ev)
        {
            try
            {
                await hub.Clients.Group(IncidentHub.PoliceAllGroup).SendAsync("PriorityDispatchExpanded", new
                {
                    incidentId = ev.IncidentId,
                    phase = PriorityDispatchPhases.Expanded,
                    dispatchWindowExpiresAt = ev.DispatchWindowExpiresAtUtc,
                    serverNow = ev.ServerNowUtc,
                    reason = ev.Reason,
                }, CancellationToken.None);
            }
            catch (Exception error)
            {
                loggerFactory.CreateLogger("PoliceAcceptance").LogWarning(error, "Decline persisted for {IncidentId}; realtime clients will recover from REST.", id);
            }
        }

        var meta = result.Metadata!;
        return Results.Ok(new DeclinePriorityResponse(
            id,
            meta.DispatchPhase,
            meta.IsPriorityForMe,
            meta.PriorityExpiresAt,
            meta.DispatchWindowExpiresAt,
            meta.ServerNow,
            meta.DeclinedByMe,
            "Đã từ chối lượt ưu tiên và mở rộng ngay cho các cán bộ lân cận."));
    }
}
