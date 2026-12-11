using System.Collections.Concurrent;

namespace PoliceBackend.Services;

// Nho tam trong RAM: lan gui gan nhat cua moi camera (chong spam) va anh lan 1
// dang cho anh lan 2 de AI kiem tra lai.
public sealed class IotEventTracker(TimeProvider clock)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastEvent = new();
    private readonly ConcurrentDictionary<Guid, PendingLook> _pending = new();

    public sealed record PendingLook(Guid EventId, Guid DeviceId, byte[] Jpeg, string Summary, DateTimeOffset CreatedAt);

    // true = duoc bat dau su kien moi; false = con trong thoi gian cho, tra ve so giay con lai.
    public bool TryStartEvent(Guid deviceId, out int retryAfterSeconds)
    {
        var now = clock.GetUtcNow();
        retryAfterSeconds = 0;
        while (true)
        {
            if (_lastEvent.TryGetValue(deviceId, out var last))
            {
                var wait = Cooldown - (now - last);
                if (wait > TimeSpan.Zero)
                {
                    retryAfterSeconds = (int)Math.Ceiling(wait.TotalSeconds);
                    return false;
                }

                if (_lastEvent.TryUpdate(deviceId, now, last)) return true;
            }
            else if (_lastEvent.TryAdd(deviceId, now))
            {
                return true;
            }
        }
    }

    public Guid RememberFirstLook(Guid deviceId, byte[] jpeg, string summary)
    {
        RemoveExpired();
        var look = new PendingLook(Guid.NewGuid(), deviceId, jpeg, summary, clock.GetUtcNow());
        _pending[look.EventId] = look;
        return look.EventId;
    }

    public PendingLook? TakeFirstLook(Guid deviceId, Guid eventId)
    {
        if (!_pending.TryRemove(eventId, out var look)) return null;
        if (look.DeviceId != deviceId || clock.GetUtcNow() - look.CreatedAt > PendingLifetime) return null;
        return look;
    }

    private void RemoveExpired()
    {
        var now = clock.GetUtcNow();
        foreach (var (id, look) in _pending)
            if (now - look.CreatedAt > PendingLifetime) _pending.TryRemove(id, out _);
    }
}
