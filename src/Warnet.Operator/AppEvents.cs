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
}
