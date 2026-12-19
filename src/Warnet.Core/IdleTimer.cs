namespace Warnet.Core;

// Tells if nobody used the mouse or keyboard for a while.
// TimeProvider is passed in, so tests can move time forward without waiting.
public sealed class IdleTimer(TimeProvider time, TimeSpan limit)
{
    private DateTimeOffset _lastActivity = time.GetUtcNow();

    public TimeSpan Limit => limit;

    // Call this when the mouse moves or a key is pressed.
    public void Reset() => _lastActivity = time.GetUtcNow();

    // True when the time since the last activity reached the limit.
    public bool IsIdle => time.GetUtcNow() - _lastActivity >= limit;
}
