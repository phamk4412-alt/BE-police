using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services;
using PoliceBackend.Services.Realtime;
using PoliceBackend.Utils;

namespace PoliceBackend.Controllers;

public static class SupportDispatchController
{
    public static async Task<IResult> GetDispatchContextAsync(
        Guid id,
        HttpContext context,
        IncidentDbContext dbContext,
        PoliceOnlineService policeOnlineService,
        PolicePresenceService policePresenceService,
        SupportDispatchService supportDispatchService,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        var incident = await dbContext.Incidents.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null)
            return Results.NotFound(new { message = "Không tìm thấy vụ việc." });

        var verification = supportDispatchService.GetVerification(id);
        var orders = supportDispatchService.GetOrders(id);
        var activeOrderedIds = supportDispatchService.GetActiveOrderedPoliceIds(id);
        var onlineAccounts = policeOnlineService.GetOnline();
        var activeLocations = policePresenceService.GetActiveLocations();

        var policeProfiles = (await dbContext.AccountProfiles.AsNoTracking()
                .Where(a => a.Status == AccountStatuses.Active)
                .Select(a => new { a.Id, a.Email, a.DisplayName, a.Role })
                .ToListAsync(cancellationToken))
            .Where(a => string.Equals(a.Role, AppRoles.Police, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var profileById = policeProfiles.ToDictionary(p => p.Id);
        var profileByEmail = policeProfiles.ToDictionary(p => p.Email.Trim(), StringComparer.OrdinalIgnoreCase);

        var locationByKey = new Dictionary<string, PoliceLocationResponse>(StringComparer.OrdinalIgnoreCase);
        foreach (var loc in activeLocations)
        {
            if (string.IsNullOrWhiteSpace(loc.Username)) continue;
            locationByKey[loc.Username.Trim()] = loc;
        }

        var incidentHasCoords = IsValidCoord(incident.Latitude, incident.Longitude);
        var officerMap = new Dictionary<Guid, DispatchAvailableOfficer>();

        // 1. Uu tien cac Cong an dang trong ca (on-duty / break) tu PoliceOnlineService.
        foreach (var online in onlineAccounts)
        {
            if (string.Equals(online.ShiftStatus, "off-duty", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!profileById.TryGetValue(online.AccountId, out var profile))
                continue;

            locationByKey.TryGetValue(profile.Email.Trim(), out var loc);
            if (loc is null) locationByKey.TryGetValue(profile.Id.ToString("D"), out loc);

            var hasLiveGps = loc is not null && IsValidCoord(loc.Latitude, loc.Longitude);
            double? distKm = hasLiveGps && incidentHasCoords
                ? Math.Round(GeoLocationUtils.CalculateDistanceKm(loc!.Latitude, loc.Longitude, incident.Latitude, incident.Longitude), 2)
                : null;

            officerMap[profile.Id] = new DispatchAvailableOfficer(
                profile.Id,
                profile.Email,
                string.IsNullOrWhiteSpace(online.DisplayName) ? profile.DisplayName : online.DisplayName,
                online.ShiftStatus,
                ShiftLabel(online.ShiftStatus),
                hasLiveGps,
                hasLiveGps ? loc!.Latitude : null,
                hasLiveGps ? loc!.Longitude : null,
                distKm,
                incident.AcceptedPoliceId == profile.Id,
                activeOrderedIds.Contains(profile.Id));
        }

        // 2. Bo sung Cong an dang chia se GPS song tren ban do (PolicePresenceService) neu chua co trong PoliceOnlineService.
        foreach (var loc in activeLocations)
        {
            if (string.IsNullOrWhiteSpace(loc.Username)) continue;
            var key = loc.Username.Trim();
            if (!profileByEmail.TryGetValue(key, out var profile))
            {
                if (!Guid.TryParse(key, out var parsedId) || !profileById.TryGetValue(parsedId, out profile))
                    continue;
            }
            if (officerMap.ContainsKey(profile.Id)) continue;
            if (string.Equals(loc.Status, "off-duty", StringComparison.OrdinalIgnoreCase)
                || string.Equals(loc.Status, "Chưa vào ca", StringComparison.OrdinalIgnoreCase))
                continue;

            var hasLiveGps = IsValidCoord(loc.Latitude, loc.Longitude);
            double? distKm = hasLiveGps && incidentHasCoords
                ? Math.Round(GeoLocationUtils.CalculateDistanceKm(loc.Latitude, loc.Longitude, incident.Latitude, incident.Longitude), 2)
                : null;

            officerMap[profile.Id] = new DispatchAvailableOfficer(
                profile.Id,
                profile.Email,
                string.IsNullOrWhiteSpace(loc.DisplayName) ? profile.DisplayName : loc.DisplayName,
                "on-duty",
                string.IsNullOrWhiteSpace(loc.Status) ? "Đang trong ca" : loc.Status,
                hasLiveGps,
                hasLiveGps ? loc.Latitude : null,
                hasLiveGps ? loc.Longitude : null,
                distKm,
                incident.AcceptedPoliceId == profile.Id,
                activeOrderedIds.Contains(profile.Id));
        }

        var availableOfficers = officerMap.Values
            .OrderByDescending(o => o.HasLiveGps)
            .ThenByDescending(o => string.Equals(o.ShiftStatus, "on-duty", StringComparison.OrdinalIgnoreCase))
            .ThenBy(o => o.DistanceKm ?? double.MaxValue)
            .ThenBy(o => o.PoliceDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var incidentResp = incident.ToResponse();
        var summary = new DispatchIncidentSummary(
            incident.Id,
            incident.Title,
            incident.Category,
            incident.Status,
            incident.Latitude,
            incident.Longitude,
            incident.District,
            incidentResp.Address,
            incident.AcceptedPoliceId,
            incident.AcceptedPoliceName,
            incident.AcceptedPoliceUsername,
            incident.PoliceAcceptedAt);

        var suggestedOrderType = incident.AcceptedPoliceId.HasValue || activeOrderedIds.Count > 0
            ? SupportDispatchOrderTypes.Reinforcement
            : SupportDispatchOrderTypes.Primary;

        return Results.Ok(new SupportDispatchContextResponse(
            summary,
            verification,
            orders,
            availableOfficers,
            suggestedOrderType,
            DateTimeOffset.UtcNow));
    }

    public static async Task<IResult> CreateDispatchOrderAsync(
        Guid id,
        CreateDispatchOrderRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        AuthService authService,
        AuditService auditService,
        SupportDispatchService supportDispatchService,
        IHubContext<IncidentHub> hubContext,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var incident = await dbContext.Incidents.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (incident is null)
            return Results.NotFound(new { message = "Không tìm thấy vụ việc." });

        if (request.PoliceAccountId == Guid.Empty)
            return Results.BadRequest(new { message = "Vui lòng chọn cán bộ Công an cần điều phối." });

        var police = await dbContext.AccountProfiles.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == request.PoliceAccountId, cancellationToken);
        if (police is null)
            return Results.NotFound(new { message = "Không tìm thấy tài khoản Công an được chọn." });
        if (!string.Equals(police.Role, AppRoles.Police, StringComparison.OrdinalIgnoreCase)
            || police.Status != AccountStatuses.Active)
            return Results.BadRequest(new { message = "Tài khoản được chọn không phải Công an đang hoạt động." });

        if (!string.IsNullOrWhiteSpace(request.OrderType)
            && !SupportDispatchOrderTypes.IsValid(request.OrderType.Trim().ToLowerInvariant()))
            return Results.BadRequest(new { message = "Loại lệnh điều phối không hợp lệ (chỉ chấp nhận primary hoặc reinforcement)." });

        var actor = authService.GetActorSnapshot(context.User);
        var (outcome, order, orders) = supportDispatchService.TryCreateOrder(
            id,
            police.Id,
            police.Email,
            police.DisplayName,
            request.OrderType,
            request.Note,
            incident.AcceptedPoliceId.HasValue,
            actor.DisplayName);

        if (outcome == CreateOrderOutcome.IncidentMarkedFakeSpam)
            return Results.Conflict(new { message = "Vụ việc đã bị đánh dấu là báo cáo giả / spam, không thể ra lệnh điều phối mới." });
        if (outcome == CreateOrderOutcome.DuplicateActiveOrder)
            return Results.Conflict(new { message = $"Cán bộ {police.DisplayName} đang có lệnh điều phối mở cho vụ việc này." });

        await auditService.WriteAsync(
            dbContext,
            context,
            action: "support.dispatch.create",
            entityType: AuditEntities.Incident,
            entityId: id.ToString(),
            summary: $"Điều phối {police.DisplayName} ({order!.OrderType}).",
            detail: $"{actor.DisplayName} ra lệnh {order.OrderType} cho {police.DisplayName} ({police.Email}). Ghi chú: {order.Note}",
            actor: actor,
            cancellationToken: cancellationToken);

        var now = DateTimeOffset.UtcNow;
        try
        {
            await hubContext.Clients.Group(IncidentHub.AdminSupportGroup).SendAsync(
                "SupportDispatchUpdated",
                new { incidentId = id, action = "order_created", order, serverNow = now },
                CancellationToken.None);
            await hubContext.Clients.Group(IncidentHub.PoliceGroup(police.Id)).SendAsync(
                "PoliceDispatchOrderIssued",
                new { incidentId = id, order, serverNow = now },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger("SupportDispatch").LogWarning(ex, "Order created for {IncidentId}; realtime clients will recover from REST.", id);
        }

        return Results.Ok(new DispatchOrderMutationResponse(
            order,
            orders,
            supportDispatchService.GetActiveOrderCount(id),
            $"Đã ra lệnh điều phối cho {police.DisplayName}."));
    }

    public static async Task<IResult> CancelDispatchOrderAsync(
        Guid id,
        Guid orderId,
        CancelDispatchOrderRequest? request,
        HttpContext context,
        IncidentDbContext dbContext,
        AuthService authService,
        AuditService auditService,
        SupportDispatchService supportDispatchService,
        IHubContext<IncidentHub> hubContext,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var incidentExists = await dbContext.Incidents.AsNoTracking()
            .AnyAsync(item => item.Id == id, cancellationToken);
        if (!incidentExists)
            return Results.NotFound(new { message = "Không tìm thấy vụ việc." });

        var actor = authService.GetActorSnapshot(context.User);
        var (outcome, order, orders) = supportDispatchService.TryCancelOrder(
            id,
            orderId,
            request?.Reason,
            actor.DisplayName);

        if (outcome == CancelOrderOutcome.NotFound)
            return Results.NotFound(new { message = "Không tìm thấy lệnh điều phối." });
        if (outcome == CancelOrderOutcome.AlreadyCancelled)
            return Results.Conflict(new { message = "Lệnh điều phối này đã được hủy trước đó." });

        await auditService.WriteAsync(
            dbContext,
            context,
            action: "support.dispatch.cancel",
            entityType: AuditEntities.Incident,
            entityId: id.ToString(),
            summary: $"Hủy lệnh điều phối của {order!.PoliceDisplayName}.",
            detail: $"{actor.DisplayName} hủy lệnh {order.Id} của {order.PoliceDisplayName}. Lý do: {order.CancelReason}",
            actor: actor,
            cancellationToken: cancellationToken);

        var now = DateTimeOffset.UtcNow;
        try
        {
            await hubContext.Clients.Group(IncidentHub.AdminSupportGroup).SendAsync(
                "SupportDispatchUpdated",
                new { incidentId = id, action = "order_cancelled", order, serverNow = now },
                CancellationToken.None);
            await hubContext.Clients.Group(IncidentHub.PoliceGroup(order.PoliceAccountId)).SendAsync(
                "PoliceDispatchOrderCancelled",
                new { incidentId = id, order, reason = order.CancelReason, serverNow = now },
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger("SupportDispatch").LogWarning(ex, "Order cancelled for {IncidentId}; realtime clients will recover from REST.", id);
        }

        return Results.Ok(new DispatchOrderMutationResponse(
            order,
            orders,
            supportDispatchService.GetActiveOrderCount(id),
            $"Đã hủy lệnh điều phối của {order.PoliceDisplayName}."));
    }

    public static async Task<IResult> UpdateVerificationAsync(
        Guid id,
        UpdateVerificationRequest request,
        HttpContext context,
        IncidentDbContext dbContext,
        AuthService authService,
        AuditService auditService,
        SupportDispatchService supportDispatchService,
        IHubContext<IncidentHub> hubContext,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var incidentExists = await dbContext.Incidents.AsNoTracking()
            .AnyAsync(item => item.Id == id, cancellationToken);
        if (!incidentExists)
            return Results.NotFound(new { message = "Không tìm thấy vụ việc." });

        var normalizedStatus = request.Status?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!SupportVerificationStatuses.IsValid(normalizedStatus))
            return Results.BadRequest(new { message = "Trạng thái xác minh không hợp lệ (unverified | verified_real | fake_spam)." });

        if (normalizedStatus == SupportVerificationStatuses.FakeSpam && string.IsNullOrWhiteSpace(request.Note))
            return Results.BadRequest(new { message = "Vui lòng nhập lý do khi đánh dấu báo cáo giả / spam." });

        var cancelActiveOrders = normalizedStatus == SupportVerificationStatuses.FakeSpam
            && (request.CancelActiveOrders ?? true);

        var actor = authService.GetActorSnapshot(context.User);
        var (verification, orders, cancelledOrders) = supportDispatchService.UpdateVerification(
            id,
            normalizedStatus,
            request.Note,
            cancelActiveOrders,
            actor.DisplayName,
            actor.Username);

        await auditService.WriteAsync(
            dbContext,
            context,
            action: "support.incident.verify",
            entityType: AuditEntities.Incident,
            entityId: id.ToString(),
            summary: $"Cập nhật xác minh vụ việc: {normalizedStatus}.",
            detail: $"{actor.DisplayName} đặt trạng thái xác minh {normalizedStatus}. Ghi chú: {verification.Note}. Tự hủy {cancelledOrders.Count} lệnh.",
            actor: actor,
            cancellationToken: cancellationToken);

        var now = DateTimeOffset.UtcNow;
        try
        {
            await hubContext.Clients.Group(IncidentHub.AdminSupportGroup).SendAsync(
                "SupportDispatchUpdated",
                new { incidentId = id, action = "verification_updated", verification, cancelledCount = cancelledOrders.Count, serverNow = now },
                CancellationToken.None);

            foreach (var cancelled in cancelledOrders)
            {
                await hubContext.Clients.Group(IncidentHub.PoliceGroup(cancelled.PoliceAccountId)).SendAsync(
                    "PoliceDispatchOrderCancelled",
                    new { incidentId = id, order = cancelled, reason = cancelled.CancelReason, serverNow = now },
                    CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger("SupportDispatch").LogWarning(ex, "Verification updated for {IncidentId}; realtime clients will recover from REST.", id);
        }

        var message = normalizedStatus switch
        {
            SupportVerificationStatuses.VerifiedReal => "Đã xác minh vụ việc là sự cố thật.",
            SupportVerificationStatuses.FakeSpam => cancelledOrders.Count > 0
                ? $"Đã đánh dấu báo cáo giả / spam và tự động hủy {cancelledOrders.Count} lệnh đang điều phối."
                : "Đã đánh dấu vụ việc là báo cáo giả / spam.",
            _ => "Đã đặt lại trạng thái chưa xác minh.",
        };

        return Results.Ok(new UpdateVerificationResponse(
            verification,
            orders,
            cancelledOrders,
            supportDispatchService.GetActiveOrderCount(id),
            message));
    }

    private static bool IsValidCoord(double lat, double lng) =>
        double.IsFinite(lat) && double.IsFinite(lng)
        && Math.Abs(lat) <= 90 && Math.Abs(lng) <= 180
        && !(lat == 0 && lng == 0);

    private static string ShiftLabel(string status) => status.ToLowerInvariant() switch
    {
        "on-duty" => "Đang trong ca",
        "break" => "Tạm nghỉ",
        _ => "Đang trực tuyến",
    };
}
