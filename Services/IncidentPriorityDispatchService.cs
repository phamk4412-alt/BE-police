namespace PoliceBackend.Services;

public static class PriorityDispatchPhases
{
    public const string PrimaryExclusive = "primary_exclusive";
    public const string Expanded = "expanded";
    public const string Accepted = "accepted";
    public const string Closed = "closed";
}

public sealed record PriorityDispatchMetadata(
    string DispatchPhase,
    bool IsPriorityForMe,
    DateTimeOffset? PriorityExpiresAt,
    DateTimeOffset? DispatchWindowExpiresAt,
    DateTimeOffset ServerNow,
    bool DeclinedByMe);

public sealed record PriorityDispatchRegistration(
    Guid IncidentId,
    string Phase,
    Guid? PrimaryPoliceId,
    string? PrimaryPoliceUsername,
    string? PrimaryPoliceName,
    double? PrimaryDistanceKm,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset PriorityExpiresAtUtc,
    DateTimeOffset DispatchWindowExpiresAtUtc);

public sealed record PriorityDispatchExpansionEvent(
    Guid IncidentId,
    DateTimeOffset DispatchWindowExpiresAtUtc,
    DateTimeOffset ServerNowUtc,
    string Reason);

public enum DeclinePriorityOutcome
{
    Success,
    NotFound,
    AlreadyAccepted,
    Forbidden,
    AlreadyExpanded
}

public sealed record DeclinePriorityResult(
    DeclinePriorityOutcome Outcome,
    PriorityDispatchMetadata? Metadata = null,
    PriorityDispatchExpansionEvent? ExpansionEvent = null);

/// <summary>
/// Theo doi trang thai dieu phoi uu tien 2 tang trong bo nho (single-instance, khong doi schema DB):
/// - 0s..10s: doc quyen cho Cong an gan nhat (#1) (primary_exclusive).
/// - 10s..40s (hoac ngay khi #1 bam Tu choi / Ban): mo rong cho khu vuc lan can (expanded).
/// </summary>
public sealed class IncidentPriorityDispatchService(TimeProvider clock)
{
    public static readonly TimeSpan PriorityExclusiveDuration = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DispatchWindowDuration = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan RetentionDuration = TimeSpan.FromHours(2);

    private readonly object _gate = new();
    private readonly Dictionary<Guid, DispatchEntry> _entries = new();

    public PriorityDispatchRegistration RegisterCreated(
        Guid incidentId,
        Guid? primaryPoliceId,
        string? primaryPoliceUsername,
        string? primaryPoliceName,
        double? primaryDistanceKm)
    {
        var now = clock.GetUtcNow();
        var hasPrimary = primaryPoliceId.HasValue;
        var phase = hasPrimary ? PriorityDispatchPhases.PrimaryExclusive : PriorityDispatchPhases.Expanded;
        var priorityExpires = hasPrimary ? now + PriorityExclusiveDuration : now;
        var windowExpires = now + DispatchWindowDuration;

        lock (_gate)
        {
            PruneExpiredLocked(now);
            _entries[incidentId] = new DispatchEntry
            {
                IncidentId = incidentId,
                PrimaryPoliceId = primaryPoliceId,
                PrimaryPoliceUsername = primaryPoliceUsername,
                PrimaryPoliceName = primaryPoliceName,
                PrimaryDistanceKm = primaryDistanceKm,
                CreatedAtUtc = now,
                PriorityExpiresAtUtc = priorityExpires,
                DispatchWindowExpiresAtUtc = windowExpires,
                Phase = phase,
            };
        }

        return new PriorityDispatchRegistration(
            incidentId,
            phase,
            primaryPoliceId,
            primaryPoliceUsername,
            primaryPoliceName,
            primaryDistanceKm,
            now,
            priorityExpires,
            windowExpires);
    }

    public bool CanPoliceSeeIncident(Guid incidentId, Guid policeId)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(incidentId, out var entry))
                return true;

            AdvancePhaseLocked(entry, now);
            return entry.Phase != PriorityDispatchPhases.PrimaryExclusive
                || entry.PrimaryPoliceId == policeId;
        }
    }

    public (bool Allowed, string? ErrorMessage) CanPoliceAcceptIncident(Guid incidentId, Guid policeId)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(incidentId, out var entry))
                return (true, null);

            AdvancePhaseLocked(entry, now);
            if (entry.Phase == PriorityDispatchPhases.PrimaryExclusive && entry.PrimaryPoliceId != policeId)
            {
                return (false, "Vụ việc đang trong thời gian ưu tiên 10 giây cho cán bộ Công an gần nhất.");
            }

            return (true, null);
        }
    }

    public PriorityDispatchMetadata? GetMetadataForPolice(Guid incidentId, Guid policeId)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(incidentId, out var entry))
                return null;

            AdvancePhaseLocked(entry, now);
            return ToMetadata(entry, policeId, now);
        }
    }

    public bool TryGetPrimaryInfo(Guid incidentId, out Guid? primaryPoliceId, out double? primaryDistanceKm)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_entries.TryGetValue(incidentId, out var entry))
            {
                AdvancePhaseLocked(entry, now);
                primaryPoliceId = entry.PrimaryPoliceId;
                primaryDistanceKm = entry.PrimaryDistanceKm;
                return true;
            }
        }

        primaryPoliceId = null;
        primaryDistanceKm = null;
        return false;
    }

    public DeclinePriorityResult TryDeclinePriority(Guid incidentId, Guid policeId)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(incidentId, out var entry))
                return new DeclinePriorityResult(DeclinePriorityOutcome.NotFound);

            AdvancePhaseLocked(entry, now);

            if (entry.Phase == PriorityDispatchPhases.Accepted)
                return new DeclinePriorityResult(DeclinePriorityOutcome.AlreadyAccepted, ToMetadata(entry, policeId, now));

            if (entry.PrimaryPoliceId != policeId)
                return new DeclinePriorityResult(DeclinePriorityOutcome.Forbidden, ToMetadata(entry, policeId, now));

            if (entry.Phase != PriorityDispatchPhases.PrimaryExclusive)
                return new DeclinePriorityResult(DeclinePriorityOutcome.AlreadyExpanded, ToMetadata(entry, policeId, now));

            entry.DeclinedPoliceIds.Add(policeId);
            entry.Phase = PriorityDispatchPhases.Expanded;
            entry.PriorityExpiresAtUtc = now;

            var expansion = new PriorityDispatchExpansionEvent(
                incidentId,
                entry.DispatchWindowExpiresAtUtc,
                now,
                "declined");

            return new DeclinePriorityResult(
                DeclinePriorityOutcome.Success,
                ToMetadata(entry, policeId, now),
                expansion);
        }
    }

    public void MarkAccepted(Guid incidentId, Guid policeId, string policeName)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(incidentId, out var entry))
                return;

            entry.Phase = PriorityDispatchPhases.Accepted;
            entry.AcceptedByPoliceId = policeId;
            entry.AcceptedByName = policeName;
            if (entry.PriorityExpiresAtUtc > now)
                entry.PriorityExpiresAtUtc = now;
        }
    }

    public void Remove(Guid incidentId)
    {
        lock (_gate)
        {
            _entries.Remove(incidentId);
        }
    }

    /// <summary>
    /// Quet va chuyen cac vu het 10s tu primary_exclusive sang expanded de ban SignalR tuc thi.
    /// </summary>
    public IReadOnlyList<PriorityDispatchExpansionEvent> DrainDueExpansions()
    {
        var now = clock.GetUtcNow();
        List<PriorityDispatchExpansionEvent>? expanded = null;

        lock (_gate)
        {
            PruneExpiredLocked(now);
            foreach (var entry in _entries.Values)
            {
                if (entry.Phase == PriorityDispatchPhases.PrimaryExclusive && now >= entry.PriorityExpiresAtUtc)
                {
                    entry.Phase = now >= entry.DispatchWindowExpiresAtUtc
                        ? PriorityDispatchPhases.Closed
                        : PriorityDispatchPhases.Expanded;

                    expanded ??= new List<PriorityDispatchExpansionEvent>();
                    expanded.Add(new PriorityDispatchExpansionEvent(
                        entry.IncidentId,
                        entry.DispatchWindowExpiresAtUtc,
                        now,
                        "timeout"));
                }
                else if (entry.Phase == PriorityDispatchPhases.Expanded && now >= entry.DispatchWindowExpiresAtUtc)
                {
                    entry.Phase = PriorityDispatchPhases.Closed;
                }
            }
        }

        return expanded ?? (IReadOnlyList<PriorityDispatchExpansionEvent>)Array.Empty<PriorityDispatchExpansionEvent>();
    }

    private static void AdvancePhaseLocked(DispatchEntry entry, DateTimeOffset now)
    {
        if (entry.Phase == PriorityDispatchPhases.Accepted)
            return;

        if (entry.Phase == PriorityDispatchPhases.PrimaryExclusive && now >= entry.PriorityExpiresAtUtc)
            entry.Phase = PriorityDispatchPhases.Expanded;

        if (entry.Phase == PriorityDispatchPhases.Expanded && now >= entry.DispatchWindowExpiresAtUtc)
            entry.Phase = PriorityDispatchPhases.Closed;
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        if (_entries.Count == 0) return;
        List<Guid>? stale = null;
        foreach (var (id, entry) in _entries)
        {
            if (now - entry.CreatedAtUtc >= RetentionDuration)
            {
                stale ??= new List<Guid>();
                stale.Add(id);
            }
        }

        if (stale is not null)
        {
            foreach (var id in stale)
                _entries.Remove(id);
        }
    }

    private static PriorityDispatchMetadata ToMetadata(DispatchEntry entry, Guid policeId, DateTimeOffset now) => new(
        entry.Phase,
        entry.Phase == PriorityDispatchPhases.PrimaryExclusive && entry.PrimaryPoliceId == policeId,
        entry.PriorityExpiresAtUtc,
        entry.DispatchWindowExpiresAtUtc,
        now,
        entry.DeclinedPoliceIds.Contains(policeId));

    private sealed class DispatchEntry
    {
        public Guid IncidentId { get; init; }
        public Guid? PrimaryPoliceId { get; init; }
        public string? PrimaryPoliceUsername { get; init; }
        public string? PrimaryPoliceName { get; init; }
        public double? PrimaryDistanceKm { get; init; }
        public DateTimeOffset CreatedAtUtc { get; init; }
        public DateTimeOffset PriorityExpiresAtUtc { get; set; }
        public DateTimeOffset DispatchWindowExpiresAtUtc { get; init; }
        public string Phase { get; set; } = PriorityDispatchPhases.Expanded;
        public HashSet<Guid> DeclinedPoliceIds { get; } = new();
        public Guid? AcceptedByPoliceId { get; set; }
        public string? AcceptedByName { get; set; }
    }
}
