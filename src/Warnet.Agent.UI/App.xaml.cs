using System.Windows;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Lock screen app of a customer PC. Two modes:
//   DEV (laptop): a normal window you can close, talks straight to the server.
//     dotnet run --project src/Warnet.Agent.UI -- --pc 3
//     dotnet run --project src/Warnet.Agent.UI -- --pc 21 --server http://localhost:5000
//   KIOSK (customer PC / Windows Sandbox only): started by the Windows Service with --kiosk.
//     Full screen, no close button, blocks Win / Alt+Tab while locked, talks to the service by named pipe.
public partial class App : Application
{
    private IAgentLink _client = null!;
    private KioskKeyboard? _keyboard;
    private MainWindow _main = null!;
    private WidgetWindow _widget = null!;
    private TopUpWindow? _topUp;
    private PcScreen? _screen;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Dark theme with C3NeT blue as the accent (used by "Primary" buttons).
        Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
        var blue = System.Windows.Media.Color.FromRgb(0x1E, 0x90, 0xFF);
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(blue, blue, blue, blue);
        foreach (var key in new[] { "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
            Resources[key] = System.Windows.Media.Brushes.White;
        var pc = int.TryParse(Arg(e.Args, "--pc"), out var n) ? n : 1;
        var server = Arg(e.Args, "--server") ?? "http://localhost:5000";

        var kiosk = e.Args.Contains("--kiosk");
        UiLog.WatchCrashes(this, keepRunning: kiosk);
        UiLog.Write($"Start PC {pc} ({(kiosk ? "kiosk" : "dev")}), PID {Environment.ProcessId}");
        _client = kiosk ? new PipeLink(pc) : new AgentClient(server, pc);
        _main = new MainWindow(_client);
        if (kiosk)
        {
            _main.EnterKiosk();
            // Block leaving keys only while the big window (lock / login / grace) is showing.
            _keyboard = new KioskKeyboard(() => _main.IsVisible);
        }
        _widget = new WidgetWindow(_client);
        MainWindow = _main;

        _client.StateChanged += OnState;
        _client.ConnectionChanged += _main.SetConnected;
        _client.Warning += _widget.ShowWarning;
        _client.PurchaseCompleted += p =>
        {
            _topUp?.Close();
            var message = p.Message ?? $"Waktu ditambah {p.Hours} jam. Terima kasih!";
            if (_screen == PcScreen.MemberHome) _main.ShowMemberMessage(message);
            else _widget.ShowBanner(message, isWarning: false);
        };
        _client.PurchaseFailed += reason =>
        {
            if (_topUp is not null) _topUp.ShowError(reason);
            else if (_screen is PcScreen.Grace or PcScreen.MemberHome or PcScreen.Locked) _main.ShowError(reason);
            else _widget.ShowBanner(reason, isWarning: true);
        };
        _widget.TopUpRequested += OpenTopUp;

        _main.Show();
        _client.Start();
    }

    // The server says what to show: lock screen, playing (widget), or grace.
    private void OnState(PcStateDto s)
    {
        var changed = s.Screen != _screen;
        _screen = s.Screen;
        switch (s.Screen)
        {
            case PcScreen.Playing:
                _widget.Update(s);
                _topUp?.Sync(s);
                if (changed) { _main.Hide(); _widget.Show(); }
                break;
            case PcScreen.MemberHome:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowMemberHome(s);
                break;
            case PcScreen.Grace:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowGrace(s);
                break;
            default:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.ShowLock(); _main.Show(); _main.Activate(); }
                _main.UpdateLock(s);
                break;
        }
    }

    private void OpenTopUp()
    {
        if (_topUp is not null) { _topUp.Activate(); return; }
        _topUp = new TopUpWindow(_client);
        _topUp.Closed += (_, _) => _topUp = null;
        _topUp.Show();
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        UiLog.Write($"Exit (code {e.ApplicationExitCode})");
        _keyboard?.Dispose();
        _client.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        base.OnExit(e);
    }
}
