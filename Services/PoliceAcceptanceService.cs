using Microsoft.EntityFrameworkCore;
using PoliceBackend.Database;
using PoliceBackend.Models;
namespace PoliceBackend.Services;

public static class PoliceAcceptanceService
{
    // EF's test-only InMemory provider has no ExecuteUpdate. Production SQL/Postgres
    // use one conditional UPDATE, so the database arbitrates across app instances.
    private static readonly SemaphoreSlim InMemoryGate = new(1, 1);
    public static async Task<bool> TryAcceptAsync(IncidentDbContext db, Guid id, Guid policeId, string name, string username, DateTimeOffset acceptedAt, CancellationToken ct)
    {
        if (db.Database.IsRelational())
            return await db.Incidents.Where(i => i.Id == id && i.AcceptedPoliceId == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(i => i.AcceptedPoliceId, policeId)
                    .SetProperty(i => i.AcceptedPoliceName, name)
                    .SetProperty(i => i.AcceptedPoliceUsername, username)
                    .SetProperty(i => i.PoliceAcceptedAt, acceptedAt)
                    .SetProperty(i => i.Status, i => i.Status == "Moi tiep nhan" ? "Da tiep nhan" : i.Status)
                    .SetProperty(i => i.LastUpdatedBy, name.Length > 120 ? name.Substring(0, 120) : name)
                    .SetProperty(i => i.UpdatedAt, acceptedAt), ct) == 1;
        if (!db.Database.IsInMemory()) throw new InvalidOperationException("Unsupported database provider.");
        await InMemoryGate.WaitAsync(ct);
        try
        {
            var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == id, ct);
            if (incident is null || incident.AcceptedPoliceId.HasValue) return false;
            incident.AcceptedPoliceId = policeId;
            incident.AcceptedPoliceName = name;
            incident.AcceptedPoliceUsername = username;
            incident.PoliceAcceptedAt = acceptedAt;
            if (incident.Status == "Moi tiep nhan") incident.Status = "Da tiep nhan";
            incident.LastUpdatedBy = name.Length > 120 ? name[..120] : name;
            incident.UpdatedAt = acceptedAt;
            await db.SaveChangesAsync(ct);
            return true;
        }
        finally { InMemoryGate.Release(); }
    }
}
