using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Warnet.Infrastructure;
using Warnet.Server;

namespace Warnet.Operator;

// Start of the operator app: one instance only, database, tray icon, idle lock timer.
public partial class App : Application
{
    private Mutex? _singleInstance;
    private System.Windows.Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private TvWindow? _tv;   // Alur 9: Layar TV antrean
    private bool _exiting;
    private uint _lastInputTick;
    private WebApplication? _web;
    private string _urls = ServerUrl;

    public const string ServerUrl = "http://localhost:5000";
    // Alur 11: an installed app (Release) listens on the LAN, port 5000 (the setup opens it in the firewall, Private only).
    // Debug stays on this laptop only unless WARNET_URLS says otherwise.
#if DEBUG
    private const string DefaultUrls = ServerUrl;
#else
    private const string DefaultUrls = "http://0.0.0.0:5000";
#endif

    protected override void OnStartup(StartupEventArgs e)
    {
        // Alur 11 installer helpers (no window, no server):
        //   --quit            ask the running copy (same Windows user) to close cleanly, then exit (upgrade / uninstall)
        //   --lan-ip-to FILE  write this PC's LAN addresses (most likely first) for the last setup page, then exit
        if (e.Args.Contains("--quit"))
        {
            if (EventWaitHandle.TryOpenExisting(QuitEventName, out var quit)) { quit.Set(); quit.Dispose(); }
            Shutdown();
            return;
        }
        if (e.Args.SkipWhile(a => a != "--lan-ip-to").Skip(1).FirstOrDefault() is { } ipFile)
        {
            try { File.WriteAllLines(ipFile, PairingService.LanAddresses()); } catch (IOException) { }
            Shutdown();
            return;
        }

        // 1. Only one copy of the app may run (it is also the server). A second start shows the hidden window.
        //    After a crash the new copy waits a little for the old one to be gone.
        _singleInstance = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst && e.Args.Contains(AfterCrashArg))
            isFirst = WaitForMutex(_singleInstance);
        if (!isFirst)
        {
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            show.Set();
            _singleInstance = null;
            Shutdown();
            return;
        }
        base.OnStartup(e);
        ListenForShowRequests();
        ListenForQuitRequests();

        // 2. Settings. Midtrans keys come from "dotnet user-secrets" (never from a file in git).
#if DEBUG
        var config = new ConfigurationBuilder().AddUserSecrets<App>(optional: true).Build();
#else
        var config = new ConfigurationBuilder().Build();   // Release: no user-secrets (keys are typed in Pengaturan -> QRIS)
#endif
        var midtrans = new MidtransOptions(
            config["Midtrans:ServerKey"],
            IsProduction: bool.TryParse(config["Midtrans:IsProduction"], out var prod) && prod);

        // 3. Web server inside this app (TD-08): customer PCs connect to http://localhost:5000/hubs/agent.
        //    Default: this laptop only (localhost). For the Windows Sandbox test set WARNET_URLS=http://0.0.0.0:5000
        //    so the sandbox can reach it (and add the firewall rule from tools/sandbox/README.md).
        var web = WebApplication.CreateSlimBuilder();
        _urls = Environment.GetEnvironmentVariable("WARNET_URLS") ?? DefaultUrls;
        web.WebHost.UseUrls(_urls);
        var services = web.Services;
        services.AddWpfBlazorWebView();
        services.AddMudServices();
        // WARNET_DB (optional, for testing): use another database file instead of the real one.
        var dbPath = Environment.GetEnvironmentVariable("WARNET_DB") ?? WarnetDbContext.DefaultDbPath;
        _crashLog = Path.Combine(Path.GetDirectoryName(dbPath)!, "logs", "crash.log");
        WatchCrashes();
        services.AddWarnetServer(dbPath, midtrans);
        services.AddSingleton<AppEvents>();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif
        _web = web.Build();
        _web.MapWarnetEndpoints();
        var sp = _web.Services;
        ServerSetup.InitializeDatabase(sp);
        // Operator screens load product photos from this app's own server over the loopback address (never leaves the laptop).
        sp.GetRequiredService<PhotoStore>().BaseUrl = LoopbackUrl(_urls);
        Resources.Add("services", sp);

        var events = sp.GetRequiredService<AppEvents>();
        events.ExitConfirmed += () => Dispatcher.Invoke(ExitForReal);
        events.RestartRequested += () => Dispatcher.BeginInvoke(RestartForReal);
        events.CrashRequested += () => Dispatcher.BeginInvoke(() => throw new InvalidOperationException("DEV: simulasi crash dari Pengaturan."));
        events.TvRequested += () => Dispatcher.BeginInvoke(() => OpenTv(sp));

        // 4. Start the server + background jobs (session clock, QRIS checks, PC notifications).
        try
        {
            Task.Run(() => _web.StartAsync()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Server tidak bisa jalan di {_urls}.\n{ex.Message}", "Billing Warnet C3NeT",
                MessageBoxButton.OK, MessageBoxImage.Error);
            _singleInstance?.ReleaseMutex();
            _singleInstance = null;
            Shutdown();
            return;
        }

        // 5. Main window. The X button only hides it to the tray.
        _window = new MainWindow();
        _window.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            _window.Hide();
            _tray?.ShowBalloonTip(3000, "Billing Warnet masih berjalan",
                "Aplikasi ada di tray. Klik kanan ikon untuk membuka atau keluar.", System.Windows.Forms.ToolTipIcon.Info);
        };
        _window.Show();

        CreateTray(events);
        StartIdleWatch(sp.GetRequiredService<OperatorSession>(), sp.GetRequiredService<OperatorService>());
    }

    private void CreateTray(AppEvents events)
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        // Alur 10: the only way out from the tray asks the operator password (the exit dialog).
        menu.Items.Add("Buka aplikasi", null, (_, _) => ShowWindow());
        menu.Items.Add("Tutup aplikasi…", null, (_, _) => { ShowWindow(); events.RequestExit(); });

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Billing Warnet C3NeT",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => ShowWindow();
    }

    // "http://0.0.0.0:5000;..." / "http://localhost:5000" -> "http://127.0.0.1:5000"
    private static string LoopbackUrl(string urls)
    {
        var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries)[0].TrimEnd('/');
        foreach (var host in new[] { "0.0.0.0", "localhost", "+", "*", "[::]" })
            first = first.Replace("://" + host + ":", "://127.0.0.1:");
        return first;
    }

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    // Every 5 seconds: did Windows see mouse/keyboard input? If not for 10 minutes -> lock.
    private void StartIdleWatch(OperatorSession session, OperatorService ops)
    {
        _lastInputTick = LastInputTick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += async (_, _) =>
        {
            var tick = LastInputTick();
            if (tick != _lastInputTick)
            {
                _lastInputTick = tick;
                session.RecordActivity();
            }
            if (session.ShouldAutoLock) await ops.LockAsync(session, "tidak ada aktivitas 10 menit");
        };
        timer.Start();
    }

    // Alur 9: the TV window goes to the second monitor (full screen) when there is one, else a normal window.
    // Closing it does not close the app; closing the app closes it.
    private void OpenTv(IServiceProvider sp)
    {
        if (_tv is not null)
        {
            if (_tv.WindowState == WindowState.Minimized) _tv.WindowState = WindowState.Normal;
            _tv.Activate();
            return;
        }
        _tv = new TvWindow(sp);
        _tv.Closed += (_, _) => _tv = null;
        var second = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (second is not null)
        {
            // Screen sizes are in pixels; WPF wants device-independent units (main window's DPI as the guess).
            var dpi = _window is null ? 1.0 : System.Windows.Media.VisualTreeHelper.GetDpi(_window).DpiScaleX;
            _tv.WindowStartupLocation = WindowStartupLocation.Manual;
            _tv.Left = second.Bounds.Left / dpi + 40;
            _tv.Top = second.Bounds.Top / dpi + 40;
            _tv.Show();
            _tv.SetFullScreen(true);
        }
        else _tv.Show();
    }

    // Password was checked and the audit log was written: now really exit.
    private void ExitForReal()
    {
        _exiting = true;
        // Alur 10: remember that the app was closed on purpose (the note after the next login says so).
        try { var conn = _web?.Services.GetRequiredService<ConnectionService>(); if (conn is not null) Task.Run(() => conn.MarkExitAsync(ConnectionService.HowClosed)).Wait(TimeSpan.FromSeconds(3)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"MarkExit: {ex.Message}"); }
        _tv?.Close();
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _web?.StopAsync().Wait(TimeSpan.FromSeconds(3));
        _tray?.Dispose();
        _singleInstance?.ReleaseMutex();
        base.OnExit(e);
    }

    // ================= Alur 10: one copy, crash log, automatic restart =================

    private const string MutexName = @"Local\Warnet.Operator";
    private const string ShowEventName = @"Local\Warnet.Operator.Show";
    private const string QuitEventName = @"Local\Warnet.Operator.Quit";

    // Alur 11: the setup (upgrade / uninstall) asks this copy to close cleanly, after it warned the person.
    private void ListenForQuitRequests()
    {
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        new Thread(() => { if (quit.WaitOne()) Dispatcher.BeginInvoke(ExitForReal); }) { IsBackground = true, Name = "quit" }.Start();
    }
    private const string AfterCrashArg = "--after-crash";
    private const int MaxRestarts = 3;
    private static readonly TimeSpan RestartPeriod = TimeSpan.FromMinutes(5);
    private string _crashLog = Path.Combine(Path.GetTempPath(), "warnet-crash.log");
    private int _crashing;

    private static bool WaitForMutex(Mutex mutex)
    {
        try { return mutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { return true; }   // the crashed copy did not release it: it is ours now
    }

    // A second start of the app signals this event: show the (maybe hidden) window.
    private void ListenForShowRequests()
    {
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var thread = new Thread(() =>
        {
            while (show.WaitOne()) Dispatcher.BeginInvoke(ShowWindow);
        }) { IsBackground = true, Name = "show-window" };
        thread.Start();
    }

    private void WatchCrashes()
    {
        DispatcherUnhandledException += (_, e) => { e.Handled = true; Crash(e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { e.SetObserved(); Log("unobserved task (app keeps running)", e.Exception); };
    }

    // Crash: write it down, mark the run as "crash", then start again (at most 3 times in 5 minutes, never a loop).
    // No scheduled task, Run key or service is used: the app restarts itself (the installer comes in Alur 11).
    private void Crash(Exception? ex)
    {
        if (Interlocked.Exchange(ref _crashing, 1) == 1) return;
        Log("CRASH", ex);
        try { var conn = _web?.Services.GetRequiredService<ConnectionService>(); if (conn is not null) Task.Run(() => conn.MarkExitAsync(ConnectionService.HowCrash)).Wait(TimeSpan.FromSeconds(3)); } catch { }
        var restart = RecentRestarts() < MaxRestarts;
        if (restart)
        {
            File.AppendAllText(RestartsFile, DateTime.UtcNow.ToString("O") + Environment.NewLine);
            try
            {
                var args = Environment.GetCommandLineArgs().Skip(1).Where(a => a != AfterCrashArg).Append(AfterCrashArg);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false });
            }
            catch (Exception startError) { Log("restart failed", startError); restart = false; }
        }
        if (!restart)
            MessageBox.Show($"Aplikasi Billing Warnet berhenti karena error ({MaxRestarts}x dalam {RestartPeriod.TotalMinutes:0} menit).\nCatatan: {_crashLog}\nWaktu pelanggan berhenti, tidak berkurang. Buka aplikasi lagi.",
                "Billing Warnet C3NeT", MessageBoxButton.OK, MessageBoxImage.Error);
        _tray?.Dispose();
        try { _web?.StopAsync().Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { _singleInstance?.ReleaseMutex(); } catch { }
        Environment.Exit(1);
    }

    // Alur 11: after "Pulihkan dari backup" (not a crash: not counted).
    private void RestartForReal()
    {
        _exiting = true;
        try
        {
            var args = Environment.GetCommandLineArgs().Skip(1).Where(a => a != AfterCrashArg).Append(AfterCrashArg);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false });
        }
        catch (Exception ex) { Log("restart after restore failed", ex); }
        _tv?.Close();
        _tray?.Dispose();
        _tray = null;
        try { _web?.StopAsync().Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { _singleInstance?.ReleaseMutex(); } catch { }
        _singleInstance = null;
        Environment.Exit(0);
    }

    private string RestartsFile => Path.Combine(Path.GetDirectoryName(_crashLog)!, "restarts.txt");

    private int RecentRestarts()
    {
        try
        {
            if (!File.Exists(RestartsFile)) return 0;
            return File.ReadAllLines(RestartsFile)
                .Count(l => DateTime.TryParse(l, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) && DateTime.UtcNow - at < RestartPeriod);
        }
        catch { return 0; }
    }

    private void Log(string what, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_crashLog)!);
            File.AppendAllText(_crashLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}: {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* nowhere to write: nothing more to do */ }
    }

    // Windows API: time (ms tick) of the last mouse or keyboard input on this PC.
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    private static uint LastInputTick()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? info.Time : 0;
    }
}
