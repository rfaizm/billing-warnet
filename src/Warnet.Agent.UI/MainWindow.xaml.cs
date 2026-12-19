using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Big window of the customer PC: lock screen, ticket login, and grace ("WAKTU KAMU HABIS").
public partial class MainWindow : Window
{
    private static readonly CultureInfo Id = new("id-ID");

    private readonly IAgentLink _client;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private TopUpControl? _graceTopUp;
    private DateTime? _cooldownUntil; // after 5 wrong tries

    public MainWindow(IAgentLink client)
    {
        InitializeComponent();
        _client = client;
        Title = $"PC {client.PcNumber:00} (dev)";
        ConnectingPcText.Text = $"PC {client.PcNumber:00}";
        PcInfoText.Text = $"PC {client.PcNumber:00}";
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        Tick();
    }

    // KIOSK MODE: full screen, always on top, no close button, Alt+F4 does nothing,
    // and the window takes the focus back when something else tries to cover it.
    public void EnterKiosk()
    {
        Title = "C3NeT";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        Topmost = true;
        Closing += (_, e) => e.Cancel = true;
        Deactivated += (_, _) =>
        {
            if (IsVisible) Dispatcher.BeginInvoke(() => { Topmost = true; Activate(); }, DispatcherPriority.ApplicationIdle);
        };
    }

    public void SetConnected(bool connected) =>
        ConnectingPanel.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;

    // Back to the lock screen (logout, time over, started).
    public void ShowLock()
    {
        _graceTopUp = null;
        GraceTopUpHost.Content = null;
        GracePanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Collapsed;
        LockPanel.Visibility = Visibility.Visible;
    }

    public void UpdateLock(PcStateDto s)
    {
        PcInfoText.Text = $"PC {s.PcNumber:00} · {s.ClassName}";
        LoginPcText.Text = $"PC {s.PcNumber:00} · kelas {s.ClassName}";
    }

    public void ShowGrace(PcStateDto s)
    {
        LockPanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Collapsed;
        GracePanel.Visibility = Visibility.Visible;
        GraceCountText.Text = $"00:{s.GraceSecondsLeft:00}";
        GracePausedText.Visibility = s.GracePaused ? Visibility.Visible : Visibility.Collapsed;
        GraceInfoText.Text = s.TicketCode is { } code ? $"PC {s.PcNumber:00} · Tiket {code}" : $"PC {s.PcNumber:00} · Tamu";

        if (_graceTopUp is null)
        {
            _graceTopUp = new TopUpControl();
            GraceTopUpHost.Content = _graceTopUp;
            _ = _graceTopUp.InitAsync(_client, inGrace: true);
        }
        else _graceTopUp.Sync(s);
    }

    public void ShowError(string message) => _graceTopUp?.ShowError(message);

    private void Tick()
    {
        var now = DateTime.Now; // this PC's clock is set to WIB
        ClockText.Text = now.ToString("HH':'mm", Id);
        DateText.Text = now.ToString("dddd, dd MMMM yyyy", Id);

        if (_cooldownUntil is { } until)
        {
            var left = (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds);
            if (left > 0) { LoginButton.IsEnabled = false; LoginError.Text = $"Terlalu banyak percobaan salah. Coba lagi dalam {left} detik."; }
            else { _cooldownUntil = null; LoginButton.IsEnabled = true; LoginError.Visibility = Visibility.Collapsed; }
        }
    }

    private void UseTicket_Click(object sender, RoutedEventArgs e)
    {
        LockPanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Visible;
        CodeBox.Text = "";
        PinBox.Password = "";
        if (_cooldownUntil is null) LoginError.Visibility = Visibility.Collapsed;
        CodeBox.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowLock();

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        if (CodeBox.Text.Length != 6 || PinBox.Password.Length != 4)
        {
            ShowLoginError("Isi kode 6 angka dan PIN 4 angka.");
            return;
        }
        LoginButton.IsEnabled = false;
        try
        {
            var r = await _client.LoginTicketAsync(CodeBox.Text, PinBox.Password);
            if (r.Ok) return; // the server sends the new state: widget appears
            PinBox.Password = "";
            ShowLoginError(r.Error ?? "Gagal masuk.");
            // "... Tunggu 60 detik." / "... dalam 42 detik." -> count down here
            if (Regex.Match(r.Error ?? "", @"(\d+) detik") is { Success: true } m)
                _cooldownUntil = DateTime.UtcNow.AddSeconds(int.Parse(m.Groups[1].Value));
        }
        catch (Exception ex) { ShowLoginError(ex.Message); }
        finally { if (_cooldownUntil is null) LoginButton.IsEnabled = true; }
    }

    private void ShowLoginError(string message)
    {
        LoginError.Text = message;
        LoginError.Visibility = Visibility.Visible;
    }

    private void Login_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Login_Click(sender, e);
        if (e.Key == Key.Escape) ShowLock();
    }

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);
}
