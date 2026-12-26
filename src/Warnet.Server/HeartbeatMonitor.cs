namespace Warnet.Server;

// Which customer PCs are online. A PC sends a heartbeat every 5 s;
// no heartbeat for 15 s -> Offline.
public sealed class HeartbeatMonitor(TimeProvider time)
{
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(15);

    private readonly Dictionary<int, DateTimeOffset> _lastBeat = [];

    public void Beat(int pcId)
    {
        lock (_lastBeat) _lastBeat[pcId] = time.GetUtcNow();
    }

    // The operator switched the PC off: Offline right away (not after 15 s).
    public void Forget(int pcId)
    {
        lock (_lastBeat) _lastBeat.Remove(pcId);
    }

    public bool IsOnline(int pcId)
    {
        lock (_lastBeat)
            return _lastBeat.TryGetValue(pcId, out var last) && time.GetUtcNow() - last < OfflineAfter;
    }

    // Alur 10: when the PC was last heard of (null = not since the app started).
    public DateTimeOffset? LastBeat(int pcId)
    {
        lock (_lastBeat) return _lastBeat.TryGetValue(pcId, out var last) ? last : null;
    }

    public IReadOnlyList<int> OnlinePcIds()
    {
        lock (_lastBeat)
        {
            var now = time.GetUtcNow();
            return _lastBeat.Where(kv => now - kv.Value < OfflineAfter).Select(kv => kv.Key).ToList();
        }
    }
}
