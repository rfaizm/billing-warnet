using System.Collections.Concurrent;

namespace Warnet.Core;

/// <summary>
/// Remembers when each PC last sent a heartbeat (TRD TD-06).
/// A PC is online if it was heard from in the last 15 seconds. Kept in memory only.
/// </summary>
public sealed class PcPresence(TimeProvider clock)
{
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(15);

    // Key = Pc.Id. Many agents call at the same time, so use a thread-safe dictionary.
    private readonly ConcurrentDictionary<int, DateTimeOffset> _lastSeen = new();

    public void MarkSeen(int pcId) => _lastSeen[pcId] = clock.GetUtcNow();

    /// <summary>False if the PC was never heard from, or not for 15 seconds or more.</summary>
    public bool IsOnline(int pcId) =>
        _lastSeen.TryGetValue(pcId, out var seen) && clock.GetUtcNow() - seen < OfflineAfter;
}
