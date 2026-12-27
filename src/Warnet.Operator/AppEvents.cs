namespace Warnet.Operator;

// Messages between the WPF window/tray and the Blazor screens.
public sealed class AppEvents
{
    public bool ExitDialogOpen { get; private set; }

    public event Action? Changed;        // a screen should redraw
    public event Action? ExitConfirmed;  // password ok -> WPF closes the app

    // Open the "Tutup aplikasi" dialog (sidebar link or tray "Keluar…").
    public void RequestExit()
    {
        ExitDialogOpen = true;
        Changed?.Invoke();
    }

    public void CancelExit()
    {
        ExitDialogOpen = false;
        Changed?.Invoke();
    }

    public void ConfirmExit() => ExitConfirmed?.Invoke();

    // Alur 9: "Tampilkan di TV" -> WPF opens (or brings forward) the TV window.
    public event Action? TvRequested;
    public void RequestTv() => TvRequested?.Invoke();

    // Alur 11 restore from backup: the app starts again with the restored database.
    public event Action? RestartRequested;
    public void RequestRestart() => RestartRequested?.Invoke();

    // DEV ONLY (Debug build, Pengaturan): simulate a crash to test the automatic restart (Alur 10).
    public event Action? CrashRequested;
    public void RequestCrash()
    {
#if DEBUG
        CrashRequested?.Invoke();
#endif
    }
}
