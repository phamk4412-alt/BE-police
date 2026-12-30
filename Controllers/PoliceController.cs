using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Mvc;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;
using PoliceBackend.Utils;

namespace PoliceBackend.Controllers;

public static class PoliceController
{
    public static async Task<IResult> CreateFieldReportAsync(
        [FromForm] CreateIncidentRequest request,
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        AuditService auditService,
        AuthService authService,
        PolicePresenceService policePresenceService,
        PoliceOnlineService policeOnlineService,
        IncidentPriorityDispatchService priorityDispatchService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        // Bind uploaded files explicitly; complex form binding may omit List<IFormFile>.
        var form = await context.Request.ReadFormAsync(cancellationToken);
        request.Images = form.Files
            .Where(file => string.Equals(file.Name, nameof(CreateIncidentRequest.Images), StringComparison.OrdinalIgnoreCase))
            .ToList();
        return await UserController.CreateIncidentAsync(request, context, environment, dbContext,
            incidentService, auditService, authService, policePresenceService, policeOnlineService,
            priorityDispatchService, hubContext, cancellationToken);
    }

    public static async Task<IResult> GetIncidentBoardAsync(
        HttpContext context,
        AuthService authService,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        IncidentPriorityDispatchService priorityDispatchService,
        string? search,
        string? status,
        string? source,
        string? district,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? sort,
        CancellationToken cancellationToken)
    {
        if (context.User.IsInRole(AppRoles.User))
            return Results.Ok(await incidentService.GetReportHistoryAsync(dbContext, authService.GetActorSnapshot(context.User), 100, cancellationToken));

        var incidents = await incidentService.GetIncidentsAsync(
            dbContext,
            new IncidentQueryParameters(search, status, source, district, from, to, sort),
            cancellationToken);

        // Canh bao camera IoT chi den Canh sat sau khi Ho tro goi xac nhan va chuyen sang.
        // Trong 0s..10s uu tien (primary_exclusive), an vu viec khoi cac Canh sat khac ngoai #1.
        if (context.User.IsInRole(AppRoles.Police))
        {
            var policeId = authService.GetAccountId(context.User);
            return Results.Ok(incidents
                .Where(item => item.Source != IotController.SourcePending
                    && (!policeId.HasValue || priorityDispatchService.CanPoliceSeeIncident(item.Id, policeId.Value)))
                .Select(item =>
                {
                    if (!policeId.HasValue) return item;
                    var meta = priorityDispatchService.GetMetadataForPolice(item.Id, policeId.Value);
                    return meta is null ? item : item with
                    {
                        DispatchPhase = meta.DispatchPhase,
                        IsPriorityForMe = meta.IsPriorityForMe,
                        PriorityExpiresAt = meta.PriorityExpiresAt,
                        DispatchWindowExpiresAt = meta.DispatchWindowExpiresAt,
                        ServerNow = meta.ServerNow,
                        DeclinedByMe = meta.DeclinedByMe,
                    };
                })
                .ToArray());
        }

        return Results.Ok(incidents);
    }

    // SOS lac dien thoai chua ai nhan, tuan thu cua so uu tien 2 tang (0s..10s chi #1, sau 10s hoac #1 tu choi thi mo rong).
    public static async Task<IResult> GetAssignedSosAsync(
        HttpContext context,
        AuthService authService,
        PolicePresenceService policePresenceService,
        IncidentPriorityDispatchService priorityDispatchService,
        IncidentDbContext dbContext,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var me = authService.GetActorSnapshot(context.User).Username;
        var policeId = authService.GetAccountId(context.User);
        var now = DateTimeOffset.UtcNow;
        var since = now - IncidentSources.SosAlertWindow;
        var pending = (await dbContext.Incidents.AsNoTracking()
                .Where(item => item.Source == IncidentSources.SosShake
                    && item.Status == IncidentStatuses.MoiTiepNhan
                    && item.AcceptedPoliceId == null)
                .ToListAsync(cancellationToken))
            .Where(item => item.CreatedAt >= since)
            .OrderByDescending(item => item.CreatedAt)
            .ToArray();
        if (pending.Length == 0) return Results.Ok(Array.Empty<PoliceSosAlertResponse>());

        var officers = policePresenceService.GetActiveLocations();
        var mine = officers.FirstOrDefault(item => string.Equals(item.Username, me, StringComparison.OrdinalIgnoreCase));
        var alerts = new List<PoliceSosAlertResponse>();
        foreach (var incident in pending)
        {
            var meta = policeId.HasValue ? priorityDispatchService.GetMetadataForPolice(incident.Id, policeId.Value) : null;
            if (policeId.HasValue && !priorityDispatchService.CanPoliceSeeIncident(incident.Id, policeId.Value))
                continue;

            var baseResponse = incident.ToResponse();
            var response = meta is null ? baseResponse : baseResponse with
            {
                DispatchPhase = meta.DispatchPhase,
                IsPriorityForMe = meta.IsPriorityForMe,
                PriorityExpiresAt = meta.PriorityExpiresAt,
                DispatchWindowExpiresAt = meta.DispatchWindowExpiresAt,
                ServerNow = meta.ServerNow,
                DeclinedByMe = meta.DeclinedByMe,
            };
            var iotCamera = response.SosCamera
                ?? await IncidentService.FindNearestActiveIotCameraAsync(dbContext, incident.Latitude, incident.Longitude, cancellationToken);
            if (iotCamera is not null && !string.IsNullOrWhiteSpace(iotCamera.LatestImageUrl))
                iotCamera = iotCamera with { LatestImageUrl = IncidentPhotoAccess.Sign(iotCamera.LatestImageUrl) };

            double? myDistanceKm = mine is null
                ? null
                : Math.Round(GeoLocationUtils.CalculateDistanceKm(mine.Latitude, mine.Longitude, incident.Latitude, incident.Longitude), 2);

            if (meta is not null)
            {
                var assignment = meta.IsPriorityForMe ? "nearest" : "broadcast";
                alerts.Add(new(
                    response,
                    myDistanceKm,
                    assignment,
                    iotCamera,
                    meta.DispatchPhase,
                    meta.IsPriorityForMe,
                    meta.PriorityExpiresAt,
                    meta.DispatchWindowExpiresAt,
                    meta.ServerNow,
                    meta.DeclinedByMe));
                continue;
            }

            if (officers.Count == 0)
            {
                alerts.Add(new(response, null, "broadcast", iotCamera, PriorityDispatchPhases.Expanded, false, null, null, now, false));
                continue;
            }
            var nearest = officers.MinBy(item => GeoLocationUtils.CalculateDistanceKm(
                item.Latitude, item.Longitude, incident.Latitude, incident.Longitude));
            if (mine is null || nearest is null || !string.Equals(nearest.Username, me, StringComparison.OrdinalIgnoreCase)) continue;
            alerts.Add(new(response, myDistanceKm, "nearest", iotCamera, PriorityDispatchPhases.PrimaryExclusive, true, null, null, now, false));
        }
        return Results.Ok(alerts);
    }

    public static async Task<IResult> UpdateIncidentStatusAsync(
        Guid id,
        UpdateIncidentStatusRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        AuditService auditService,
        AuthService authService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var normalizedStatus = incidentService.NormalizeStatus(request.Status);

        if (context.User.Identity?.IsAuthenticated == true
            && !incidentService.CanUpdateIncidentStatus(actor.Role, normalizedStatus))
        {
            await auditService.WriteAsync(
                dbContext,
                context,
                action: AuditActions.UpdateIncidentDenied,
                entityType: AuditEntities.Incident,
                entityId: id.ToString(),
                summary: "Bi tu choi cap nhat trang thai.",
                detail: $"{actor.DisplayName} khong du quyen cap nhat trang thai sang {normalizedStatus}.",
                actor: actor,
                cancellationToken: cancellationToken);

            return Results.Json(
                new { message = "Vai tro hien tai khong du quyen cap nhat trang thai nay." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        UpdateIncidentStatusResult? result;
        try
        {
            result = await incidentService.UpdateIncidentStatusAsync(dbContext, hubContext, id, request, actor, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { message = "Hồ sơ đã thay đổi. Hãy tải lại trước khi cập nhật trạng thái." });
        }

        if (result is null)
        {
            return Results.NotFound(new { message = "Khong tim thay vu viec." });
        }

        await auditService.WriteAsync(
            dbContext,
            context,
            action: AuditActions.UpdateIncidentStatus,
            entityType: AuditEntities.Incident,
            entityId: result.Incident.Id.ToString(),
            summary: "Cap nhat trang thai vu viec.",
            detail: $"{actor.DisplayName} cap nhat vu viec {result.Incident.Title} sang {result.Incident.Status}.",
            actor: actor,
            cancellationToken: cancellationToken);

        return Results.Ok(result);
    }

    public static async Task<IResult> DeleteIncidentAsync(
        Guid id,
        HttpContext context,
        IncidentDbContext dbContext,
        IncidentService incidentService,
        AuditService auditService,
        AuthService authService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = authService.GetActorSnapshot(context.User);
            var deletedIncident = await incidentService.DeleteIncidentAsync(
                dbContext,
                hubContext,
                id,
                cancellationToken);

            if (deletedIncident is null)
            {
                return Results.NotFound(new { message = "Khong tim thay vu viec." });
            }

            await auditService.WriteAsync(
                dbContext,
                context,
                action: AuditActions.DeleteIncident,
                entityType: AuditEntities.Incident,
                entityId: deletedIncident.Id.ToString(),
                summary: "Xoa vu viec.",
                detail: $"{actor.DisplayName} xoa vu viec {deletedIncident.Title}.",
                actor: actor,
                cancellationToken: cancellationToken);

            return Results.NoContent();
        }
        catch (Exception ex)
        {
            return Results.Json(
                new { message = "Loi khi xoa vu viec.", error = ex.Message },
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    public static async Task<IResult> GetHotspotsAsync(
        IncidentDbContext dbContext,
        IncidentService incidentService,
        CancellationToken cancellationToken)
    {
        return Results.Ok(await incidentService.GetHotspotsAsync(dbContext, cancellationToken));
    }

    public static async Task<IResult> GetPatrolVehiclesAsync(
        IncidentDbContext dbContext,
        IncidentService incidentService,
        CancellationToken cancellationToken)
    {
        return Results.Ok(await incidentService.GetPatrolVehiclesAsync(dbContext, cancellationToken));
    }

    public static IResult GetActivePoliceLocations(
        PolicePresenceService policePresenceService)
    {
        return Results.Ok(policePresenceService.GetActiveLocations());
    }

    public static async Task<IResult> UpdateMyLocationAsync(
        PoliceLocationRequest request,
        HttpContext context,
        AuthService authService,
        PolicePresenceService policePresenceService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var (location, error) = policePresenceService.UpdateLocation(actor, request);

        if (location is null)
        {
            return Results.BadRequest(new { message = error });
        }

        await hubContext.Clients.All.SendAsync("PoliceLocationUpdated", location, cancellationToken);
        await hubContext.Clients.All.SendAsync(
            "PoliceLocationsSnapshot",
            policePresenceService.GetActiveLocations(),
            cancellationToken);

        return Results.Ok(location);
    }

    public static async Task<IResult> EndMyShiftAsync(
        string? username,
        HttpContext context,
        AuthService authService,
        PolicePresenceService policePresenceService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var actor = authService.GetActorSnapshot(context.User);
        var removed = policePresenceService.RemoveLocation(username)
            ?? policePresenceService.RemoveLocation(actor);

        if (removed is not null)
        {
            await hubContext.Clients.All.SendAsync("PoliceLocationRemoved", removed, cancellationToken);
            await hubContext.Clients.All.SendAsync(
                "PoliceLocationsSnapshot",
                policePresenceService.GetActiveLocations(),
                cancellationToken);
        }

        return Results.NoContent();
    }

    public static async Task<IResult> EndMyShiftByRequestAsync(
        EndPoliceShiftRequest request,
        PolicePresenceService policePresenceService,
        IHubContext<IncidentHub> hubContext,
        CancellationToken cancellationToken)
    {
        var removed = policePresenceService.RemoveLocation(request.Username);

        if (removed is not null)
        {
            await hubContext.Clients.All.SendAsync("PoliceLocationRemoved", removed, cancellationToken);
            await hubContext.Clients.All.SendAsync(
                "PoliceLocationsSnapshot",
                policePresenceService.GetActiveLocations(),
                cancellationToken);
        }

        return Results.NoContent();
    }
}
