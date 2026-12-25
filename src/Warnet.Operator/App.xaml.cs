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

    protected override void OnStartup(StartupEventArgs e)
    {
        // 1. Only one copy of the app may run (it is also the server).
        _singleInstance = new Mutex(true, @"Local\Warnet.Operator", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("Aplikasi Billing Warnet sudah berjalan.\nCek ikon di pojok kanan bawah (tray).",
                "Billing Warnet C3NeT", MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstance = null;
            Shutdown();
            return;
        }
        base.OnStartup(e);

        // 2. Settings. Midtrans keys come from "dotnet user-secrets" (never from a file in git).
        var config = new ConfigurationBuilder().AddUserSecrets<App>(optional: true).Build();
        var midtrans = new MidtransOptions(
            config["Midtrans:ServerKey"],
            IsProduction: bool.TryParse(config["Midtrans:IsProduction"], out var prod) && prod);

        // 3. Web server inside this app (TD-08): customer PCs connect to http://localhost:5000/hubs/agent.
        //    Default: this laptop only (localhost). For the Windows Sandbox test set WARNET_URLS=http://0.0.0.0:5000
        //    so the sandbox can reach it (and add the firewall rule from tools/sandbox/README.md).
        var web = WebApplication.CreateSlimBuilder();
        _urls = Environment.GetEnvironmentVariable("WARNET_URLS") ?? ServerUrl;
        web.WebHost.UseUrls(_urls);
        var services = web.Services;
        services.AddWpfBlazorWebView();
        services.AddMudServices();
        // WARNET_DB (optional, for testing): use another database file instead of the real one.
        var dbPath = Environment.GetEnvironmentVariable("WARNET_DB") ?? WarnetDbContext.DefaultDbPath;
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
        menu.Items.Add("Buka", null, (_, _) => ShowWindow());
        menu.Items.Add("Keluar…", null, (_, _) => { ShowWindow(); events.RequestExit(); });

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
