using PoliceBackend.Models;

namespace PoliceBackend.Services;

public enum CreateOrderOutcome
{
    Success,
    IncidentMarkedFakeSpam,
    DuplicateActiveOrder
}

public enum CancelOrderOutcome
{
    Success,
    NotFound,
    AlreadyCancelled
}

/// <summary>
/// Luu tru in-memory thread-safe cho trang thai xac minh va danh sach lenh dieu phoi cua Ho tro
/// (khong doi schema DB; ghi vet qua AuditLogs khi co thao tac).
/// </summary>
public sealed class SupportDispatchService(TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, SupportVerificationState> _verifications = new();
    private readonly Dictionary<Guid, List<SupportDispatchOrder>> _ordersByIncident = new();

    public SupportVerificationState GetVerification(Guid incidentId)
    {
        lock (_gate)
        {
            return _verifications.TryGetValue(incidentId, out var state)
                ? state
                : new SupportVerificationState(SupportVerificationStatuses.Unverified, string.Empty, null, null, null);
        }
    }

    public IReadOnlyList<SupportDispatchOrder> GetOrders(Guid incidentId)
    {
        lock (_gate)
        {
            return _ordersByIncident.TryGetValue(incidentId, out var list)
                ? list.OrderByDescending(item => item.CreatedAt).ToArray()
                : Array.Empty<SupportDispatchOrder>();
        }
    }

    public int GetActiveOrderCount(Guid incidentId)
    {
        lock (_gate)
        {
            if (!_ordersByIncident.TryGetValue(incidentId, out var list))
                return 0;
            return list.Count(item => item.Status == SupportDispatchOrderStatuses.Dispatched);
        }
    }

    public HashSet<Guid> GetActiveOrderedPoliceIds(Guid incidentId)
    {
        lock (_gate)
        {
            if (!_ordersByIncident.TryGetValue(incidentId, out var list))
                return new HashSet<Guid>();
            return list
                .Where(item => item.Status == SupportDispatchOrderStatuses.Dispatched)
                .Select(item => item.PoliceAccountId)
                .ToHashSet();
        }
    }

    public (CreateOrderOutcome Outcome, SupportDispatchOrder? Order, IReadOnlyList<SupportDispatchOrder> Orders) TryCreateOrder(
        Guid incidentId,
        Guid policeAccountId,
        string policeUsername,
        string policeDisplayName,
        string? requestedOrderType,
        string? note,
        bool incidentAlreadyHasAcceptedPolice,
        string createdByName)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_verifications.TryGetValue(incidentId, out var verification)
                && verification.Status == SupportVerificationStatuses.FakeSpam)
            {
                return (CreateOrderOutcome.IncidentMarkedFakeSpam, null, GetOrdersLocked(incidentId));
            }

            if (!_ordersByIncident.TryGetValue(incidentId, out var list))
            {
                list = new List<SupportDispatchOrder>();
                _ordersByIncident[incidentId] = list;
            }

            var hasActiveSameOfficer = list.Any(item =>
                item.PoliceAccountId == policeAccountId
                && item.Status == SupportDispatchOrderStatuses.Dispatched);
            if (hasActiveSameOfficer)
            {
                return (CreateOrderOutcome.DuplicateActiveOrder, null, GetOrdersLocked(incidentId));
            }

            var hasAnyActive = list.Any(item => item.Status == SupportDispatchOrderStatuses.Dispatched);
            var orderType = SupportDispatchOrderTypes.IsValid(requestedOrderType?.Trim().ToLowerInvariant())
                ? requestedOrderType!.Trim().ToLowerInvariant()
                : (incidentAlreadyHasAcceptedPolice || hasAnyActive
                    ? SupportDispatchOrderTypes.Reinforcement
                    : SupportDispatchOrderTypes.Primary);

            var cleanNote = (note ?? string.Empty).Trim();
            if (cleanNote.Length > 500) cleanNote = cleanNote[..500];

            var order = new SupportDispatchOrder(
                Guid.NewGuid(),
                incidentId,
                policeAccountId,
                policeUsername,
                policeDisplayName,
                orderType,
                cleanNote,
                SupportDispatchOrderStatuses.Dispatched,
                createdByName,
                now);

            list.Add(order);
            return (CreateOrderOutcome.Success, order, GetOrdersLocked(incidentId));
        }
    }

    public (CancelOrderOutcome Outcome, SupportDispatchOrder? Order, IReadOnlyList<SupportDispatchOrder> Orders) TryCancelOrder(
        Guid incidentId,
        Guid orderId,
        string? reason,
        string cancelledByName)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_ordersByIncident.TryGetValue(incidentId, out var list))
                return (CancelOrderOutcome.NotFound, null, Array.Empty<SupportDispatchOrder>());

            var index = list.FindIndex(item => item.Id == orderId);
            if (index < 0)
                return (CancelOrderOutcome.NotFound, null, GetOrdersLocked(incidentId));

            var existing = list[index];
            if (existing.Status == SupportDispatchOrderStatuses.Cancelled)
                return (CancelOrderOutcome.AlreadyCancelled, existing, GetOrdersLocked(incidentId));

            var cleanReason = (reason ?? string.Empty).Trim();
            if (cleanReason.Length > 500) cleanReason = cleanReason[..500];

            var updated = existing with
            {
                Status = SupportDispatchOrderStatuses.Cancelled,
                CancelledByName = cancelledByName,
                CancelledAt = now,
                CancelReason = string.IsNullOrWhiteSpace(cleanReason) ? "Hỗ trợ hủy lệnh điều phối." : cleanReason,
            };

            list[index] = updated;
            return (CancelOrderOutcome.Success, updated, GetOrdersLocked(incidentId));
        }
    }

    public (SupportVerificationState Verification, IReadOnlyList<SupportDispatchOrder> Orders, IReadOnlyList<SupportDispatchOrder> CancelledOrders) UpdateVerification(
        Guid incidentId,
        string status,
        string? note,
        bool cancelActiveOrders,
        string actorName,
        string actorUsername)
    {
        var now = clock.GetUtcNow();
        var cleanNote = (note ?? string.Empty).Trim();
        if (cleanNote.Length > 500) cleanNote = cleanNote[..500];

        lock (_gate)
        {
            var state = new SupportVerificationState(
                status,
                cleanNote,
                status == SupportVerificationStatuses.Unverified ? null : actorName,
                status == SupportVerificationStatuses.Unverified ? null : actorUsername,
                status == SupportVerificationStatuses.Unverified ? null : now);

            _verifications[incidentId] = state;

            var cancelled = new List<SupportDispatchOrder>();
            if (status == SupportVerificationStatuses.FakeSpam && cancelActiveOrders
                && _ordersByIncident.TryGetValue(incidentId, out var list))
            {
                var cancelReason = string.IsNullOrWhiteSpace(cleanNote)
                    ? "Vụ việc được xác minh là báo cáo giả / spam."
                    : $"Báo cáo giả / spam: {cleanNote}";

                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i].Status != SupportDispatchOrderStatuses.Dispatched) continue;
                    var updated = list[i] with
                    {
                        Status = SupportDispatchOrderStatuses.Cancelled,
                        CancelledByName = actorName,
                        CancelledAt = now,
                        CancelReason = cancelReason,
                    };
                    list[i] = updated;
                    cancelled.Add(updated);
                }
            }

            return (state, GetOrdersLocked(incidentId), cancelled);
        }
    }

    public void RemoveIncident(Guid incidentId)
    {
        lock (_gate)
        {
            _verifications.Remove(incidentId);
            _ordersByIncident.Remove(incidentId);
        }
    }

    private IReadOnlyList<SupportDispatchOrder> GetOrdersLocked(Guid incidentId) =>
        _ordersByIncident.TryGetValue(incidentId, out var list)
            ? list.OrderByDescending(item => item.CreatedAt).ToArray()
            : Array.Empty<SupportDispatchOrder>();
}
