using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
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
    private FoodWindow? _food;   // Alur 8
    private PcScreen? _screen;
    private DateTime _commandUntil;   // restart / shutdown screen stays until then
    private DispatcherTimer? _appsTimer;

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
        // Alur 11 dev: --unpaired = act like a new, unregistered PC (code + pairing); the key goes to a test folder
        // (--data <folder>, default %TEMP%\warnet-agent-test\<machine>), never to C:\ProgramData.
        var unpaired = e.Args.Contains("--unpaired");
        var keys = unpaired ? new Warnet.Contracts.AgentKeyStore(Arg(e.Args, "--data")
            ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "warnet-agent-test", Environment.MachineName)) : null;
        _client = kiosk ? new PipeLink(pc, server) : new AgentClient(server, pc, keys);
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
        _client.ConnectionChanged += OnConnection;
        _client.PairingChanged += OnPairing;
        _client.Warning += _widget.ShowWarning;
        _client.PurchaseCompleted += p =>
        {
            if (p.Hours == 0 && p.Message is { } foodText)   // Alur 8: food paid
            {
                _food?.Close();
                _widget.ShowBanner(foodText, isWarning: false);
                return;
            }
            _topUp?.Close();
            var message = p.Message ?? $"Waktu ditambah {p.Hours} jam. Terima kasih!";
            if (_screen == PcScreen.MemberHome) _main.ShowMemberMessage(message);
            else _widget.ShowBanner(message, isWarning: false);
        };
        _client.PurchaseFailed += reason =>
        {
            if (_food is not null && reason.StartsWith("Pesan makanan")) { _food.ShowError(reason); return; }
            if (_topUp is not null) _topUp.ShowError(reason);
            else if (_screen is PcScreen.Grace or PcScreen.MemberHome or PcScreen.Locked) _main.ShowError(reason);
            else _widget.ShowBanner(reason, isWarning: true);
        };
        _widget.TopUpRequested += OpenTopUp;
        _widget.FoodRequested += OpenFood;
        _client.CommandReceived += OnCommand;
        if (kiosk)
        {
            // Apps with a window, for "Blokir" in the operator panel. Kiosk only: the dev laptop's apps are never sent.
            _appsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _appsTimer.Tick += async (_, _) =>
            {
                try { await _client.ReportAppsAsync(await Task.Run(RunningApps)); }
                catch { /* not connected: try again in 5 s */ }
            };
            _appsTimer.Start();
        }

        _main.Show();
        _client.Start();
    }

    // Alur 6: the operator restarts / switches off this PC.
    private void OnCommand(AgentCommand cmd)
    {
        _topUp?.Close();
        _widget.Hide();
        _main.Show();
        _main.Activate();
        _commandUntil = DateTime.UtcNow.AddSeconds(cmd == AgentCommand.Restart ? 10 : 55);
        if (cmd == AgentCommand.Restart)
            _main.ShowNotice("🔄", "PC SEDANG RESTART…", "Tunggu sebentar. Waktu kamu berhenti dan lanjut otomatis.");
        else
            _main.ShowNotice("🔌", "PC DIMATIKAN OPERATOR", "Sesi selesai. Sisa waktu member / tiket tetap tersimpan. (Simulasi: PC hidup lagi dalam 1 menit.)");
        _screen = null; // the next state draws everything again
    }

    // Alur 10: lost the server (cable, switch, operator app closed): the big window comes over the customer's apps
    // (they stay open) with PC-10. Back: the next state from the server decides the screen again.
    private void OnConnection(bool connected)
    {
        _main.SetConnected(connected, _client.State);
        if (connected) { _screen = null; return; }
        _topUp?.Close();
        _food?.Close();
        _widget.Hide();
        _main.Show();
        _main.Activate();
    }

    // Alur 11: "PC BELUM TERDAFTAR" covers everything until the operator registered this PC.
    private void OnPairing(Warnet.Contracts.PairingInfo? info)
    {
        _main.ShowPairing(info);
        if (info is null) { _screen = null; return; }
        _topUp?.Close();
        _food?.Close();
        _widget.Hide();
        _main.Show();
        _main.Activate();
    }

    private string? _lastNotice;

    // The server says what to show: lock screen, playing (widget), grace, paused, or "dicek".
    private void OnState(PcStateDto s)
    {
        // Alur 10: "Tersambung lagi. Waktu kamu tidak berkurang." (shown once while playing; the lock screen shows its own note)
        if (s.Notice != _lastNotice)
        {
            _lastNotice = s.Notice;
            if (s.Notice is { } n && s.Screen == PcScreen.Playing) _widget.ShowBanner(n, isWarning: false);
        }
        if (DateTime.UtcNow < _commandUntil) return; // restart / shutdown screen stays
        var changed = s.Screen != _screen;
        _screen = s.Screen;
        if (s.Screen is not (PcScreen.Paused or PcScreen.Checking or PcScreen.Held)) _main.HideNotice();
        switch (s.Screen)
        {
            case PcScreen.Paused:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowNotice("⏸", "PC DIKUNCI OPERATOR", "Waktu berhenti. Tunggu operator membuka kunci.", s.SecondsLeft);
                break;
            case PcScreen.Checking:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowNotice("🛠", "PC SEDANG DICEK", "PC ini sedang diperiksa operator. Silakan pakai PC lain.");
                break;
            case PcScreen.Held:   // Alur 9: kept for someone in the queue (the server refuses logins here)
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowNotice("⏳", "PC INI SEDANG DITAHAN",
                    "Untuk pelanggan yang antre. Login di PC ini belum bisa.\nNamamu dipanggil? Datang ke kasir dulu.\n\nPunya tiket atau akun member? Pakai PC lain yang kosong.");
                break;
            case PcScreen.Playing:
                _widget.Update(s);
                _topUp?.Sync(s);
                _food?.Sync(s);
                if (changed) { _main.Hide(); _widget.Show(); }
                break;
            case PcScreen.MemberHome:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }
                _main.ShowMemberHome(s);
                break;
            case PcScreen.Grace:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.Show(); _main.Activate(); }   // a food QR stays open: grace waits for it
                _main.ShowGrace(s);
                break;
            default:
                if (changed) { _topUp?.Close(); _widget.Hide(); _main.ShowLock(); _main.Show(); _main.Activate(); }
                _main.UpdateLock(s);
                break;
        }
    }

    // "chrome.exe", "steam.exe": programs with a window in this user session (not our own, not Explorer).
    private static List<string> RunningApps()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var names = new HashSet<string>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.SessionId == session && p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0)
                    names.Add(p.ProcessName.ToLowerInvariant() + ".exe");
            }
            catch { /* process ended / no access */ }
            finally { p.Dispose(); }
        }
        names.RemoveWhere(n => n.StartsWith("warnet.") || n is "explorer.exe" or "applicationframehost.exe" or "textinputhost.exe");
        return [.. names.Order()];
    }

    // Alur 8: "Pesan Makanan" (only while playing: the widget is shown only then).
    private void OpenFood()
    {
        if (_food is not null) { _food.Activate(); return; }
        _food = new FoodWindow(_client);
        _food.Closed += (_, _) => _food = null;
        _food.Show();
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
        _appsTimer?.Stop();
        _client.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        base.OnExit(e);
    }
}
