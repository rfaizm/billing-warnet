using Warnet.Core;

namespace Warnet.Server;

// Who is logged in at the counter right now, the open shift, and if the screen is locked.
// Lives in memory while the app runs. Screens listen to "Changed" to redraw.
public sealed class OperatorSession(TimeProvider time)
{
    public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(10);

    private readonly IdleTimer _idle = new(time, IdleLimit);

    public Operator? Operator { get; private set; }
    public Shift? Shift { get; private set; }
    public bool IsLocked { get; private set; }

    public event Action? Changed;

    public void SignIn(Operator op, Shift? openShift)
    {
        Operator = op;
        Shift = openShift;
        IsLocked = false;
        _idle.Reset();
        Changed?.Invoke();
    }

    public void SetShift(Shift shift)
    {
        Shift = shift;
        Changed?.Invoke();
    }

    public void SignOut()
    {
        Operator = null;
        Shift = null;
        IsLocked = false;
        Changed?.Invoke();
    }

    // Mouse or keyboard was used: start the 10 minute count again.
    public void RecordActivity() => _idle.Reset();

    // True when someone is logged in, not locked yet, and idle for 10 minutes.
    public bool ShouldAutoLock => Operator is not null && !IsLocked && _idle.IsIdle;

    // Only OperatorService changes this, because it also writes the audit log.
    internal void SetLocked(bool locked)
    {
        IsLocked = locked;
        if (!locked) _idle.Reset();
        Changed?.Invoke();
    }
}
