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
        MemberPanel.Init(client);
        RegisterPanel.BackRequested += async () =>
        {
            try { await _client.CancelPurchaseAsync(); } catch { /* not connected: nothing to cancel */ }
            ShowLock();
        };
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

    private DateTime? _lostAt;
    private PairingInfo? _pairing;
    private string? _bannerShown;
    private void BannerImage_Failed(object sender, ExceptionRoutedEventArgs e) => BannerImage.Visibility = Visibility.Collapsed;

    // Alur 11 PC-11: not registered. null = registered (back to the normal screens).
    public void ShowPairing(PairingInfo? info)
    {
        _pairing = info;
        PairPanel.Visibility = info is null ? Visibility.Collapsed : Visibility.Visible;
        if (info is null) return;
        PairDigits.ItemsSource = info.Code.Select(c => c.ToString()).ToList();
        PairMachineText.Text = info.MachineName;
        PairIpText.Text = info.Ip;
        UpdatePairLeft();
    }

    private void UpdatePairLeft()
    {
        if (_pairing is { } p)
        {
            var left = p.ExpiresUtc - DateTime.UtcNow;
            PairLeftText.Text = left > TimeSpan.Zero ? $"{(int)left.TotalMinutes:00}:{left.Seconds:00}" : "00:00";
        }
    }

    // The spinner only spins while it is shown (a hidden endless animation still costs CPU).
    // Not connected: the last known time left (it does not change: the server stopped the clock), or "PC ini belum bisa dipakai."
    public void SetConnected(bool connected, PcStateDto? last = null)
    {
        ConnectingPanel.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        ConnectingRing.IsIndeterminate = !connected;
        _lostAt = connected ? null : DateTime.UtcNow;
        if (connected) return;
        var playing = last?.Screen is PcScreen.Playing or PcScreen.Grace or PcScreen.Paused;
        ConnectingTimeText.Text = playing ? $"Sisa waktu {last!.SecondsLeft / 3600:00}:{last.SecondsLeft / 60 % 60:00}:{last.SecondsLeft % 60:00}" : "PC ini belum bisa dipakai.";
        ConnectingTimeText.FontSize = playing ? 36 : 22;
        ConnectingCalmText.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        UpdateTries();
    }

    // "Koneksi terputus · mencoba lagi (n)": the PC tries again every 3 seconds.
    private void UpdateTries()
    {
        if (_lostAt is { } at) ConnectingTriesText.Text = $"Koneksi terputus · mencoba lagi ({1 + (int)(DateTime.UtcNow - at).TotalSeconds / 3})";
    }

    // Back to the lock screen (logout, time over, started).
    public void ShowLock()
    {
        _graceTopUp = null;
        GraceTopUpHost.Content = null;
        GracePanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Collapsed;
        RegisterPanel.Visibility = Visibility.Collapsed;
        MemberPanel.Visibility = Visibility.Collapsed;
        MemberPanel.Reset();
        RegisterPanel.Clear();
        MemberPassBox.Password = "";
        ForgotText.Visibility = Visibility.Collapsed;
        LockPanel.Visibility = Visibility.Visible;
    }

    public void UpdateLock(PcStateDto s)
    {
        LockNoteText.Text = s.Notice ?? "";
        LockNoteBox.Visibility = s.Notice is null ? Visibility.Collapsed : Visibility.Visible;
        PcInfoText.Text = $"PC {s.PcNumber:00} · {s.ClassName}";
        Title = $"PC {s.PcNumber:00} (dev)";   // Alur 11: a paired PC learns its number from the server
        ConnectingPcText.Text = $"PC {s.PcNumber:00}";
        LoginPcText.Text = $"PC {s.PcNumber:00} · kelas {s.ClassName}";
        // Member feature OFF: no member box, no promo.
        MemberBox.Visibility = s.MemberFeature ? Visibility.Visible : Visibility.Collapsed;
        PromoText.Text = s.Promo ?? "";
        if (s.BannerImage != _bannerShown)   // Alur 11: load the picture only when it changes
        {
            _bannerShown = s.BannerImage;
            BannerImage.Source = null;
            BannerImage.Visibility = Visibility.Collapsed;
            if (s.BannerImage is not null)
            {
                // A missing or damaged picture: nothing shown (the text stays).
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(_client.ServerUrl.TrimEnd('/') + s.BannerImage);
                bmp.DecodePixelWidth = 824;
                bmp.DownloadFailed += (_, _) => BannerImage.Visibility = Visibility.Collapsed;
                bmp.DecodeFailed += (_, _) => BannerImage.Visibility = Visibility.Collapsed;
                bmp.EndInit();
                BannerImage.Source = bmp;
                BannerImage.Visibility = Visibility.Visible;
            }
        }
        // A registration waiting for payment (cash code / QRIS) stays on screen.
        if (s.PendingOrder is not null || s.OpenQris is not null)
        {
            if (RegisterPanel.Visibility != Visibility.Visible) OpenRegister();
            RegisterPanel.Sync(s);
        }
        else if (RegisterPanel.Visibility == Visibility.Visible) RegisterPanel.Sync(s);
    }

    // Member on the saldo screen (or the "Ganti password" step).
    public void ShowMemberHome(PcStateDto s)
    {
        LockPanel.Visibility = LoginPanel.Visibility = RegisterPanel.Visibility = GracePanel.Visibility = Visibility.Collapsed;
        MemberPanel.Visibility = Visibility.Visible;
        MemberPanel.Show(s);
    }

    public void ShowMemberMessage(string message) => MemberPanel.ShowSuccess(message);

    public void ShowGrace(PcStateDto s)
    {
        LockPanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Collapsed;
        GracePanel.Visibility = Visibility.Visible;
        GraceCountText.Text = $"00:{s.GraceSecondsLeft:00}";
        GracePausedText.Visibility = s.GracePaused ? Visibility.Visible : Visibility.Collapsed;
        GraceInfoText.Text = s.Member is { } m ? $"PC {s.PcNumber:00} · Member {m.Username}"
            : s.TicketCode is { } code ? $"PC {s.PcNumber:00} · Tiket {code}" : $"PC {s.PcNumber:00} · Tamu";

        if (_graceTopUp is null)
        {
            _graceTopUp = new TopUpControl();
            GraceTopUpHost.Content = _graceTopUp;
            _ = _graceTopUp.InitAsync(_client, inGrace: true);
        }
        else _graceTopUp.Sync(s);
    }

    // Alur 6: a big message that covers everything (time = "sisa 01:20:00" while paused).
    public void ShowNotice(string icon, string title, string text, long? secondsLeft = null)
    {
        NoticeIcon.Text = icon;
        NoticeTitle.Text = title;
        NoticeText.Text = text;
        NoticePcText.Text = PcInfoText.Text;
        NoticeTime.Visibility = secondsLeft is null ? Visibility.Collapsed : Visibility.Visible;
        if (secondsLeft is { } s) NoticeTime.Text = TimeSpan.FromSeconds(s).ToString(@"hh\:mm\:ss");
        NoticePanel.Visibility = Visibility.Visible;
    }

    public void HideNotice() => NoticePanel.Visibility = Visibility.Collapsed;

    public void ShowError(string message)
    {
        if (_graceTopUp is not null) _graceTopUp.ShowError(message);
        else if (MemberPanel.Visibility == Visibility.Visible) MemberPanel.ShowError(message);
        else if (RegisterPanel.Visibility == Visibility.Visible) RegisterPanel.ShowError(message);
    }

    private void Tick()
    {
        UpdateTries();
        UpdatePairLeft();
        var now = DateTime.Now; // this PC's clock is set to WIB
        ClockText.Text = now.ToString("HH':'mm", Id);
        DateText.Text = now.ToString("dddd, dd MMMM yyyy", Id);

        if (_cooldownUntil is { } until)
        {
            var left = (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds);
            var text = $"Terlalu banyak percobaan salah. Coba lagi dalam {left} detik.";
            if (left > 0)
            {
                LoginButton.IsEnabled = MemberLoginButton.IsEnabled = false;
                LoginError.Text = MemberError.Text = text;
                MemberError.Visibility = Visibility.Visible;
            }
            else
            {
                _cooldownUntil = null;
                LoginButton.IsEnabled = MemberLoginButton.IsEnabled = true;
                LoginError.Visibility = MemberError.Visibility = Visibility.Collapsed;
            }
        }
    }

    // ---- member box on the lock screen ----

    private async void MemberLogin_Click(object sender, RoutedEventArgs e)
    {
        if (MemberUserBox.Text.Trim().Length == 0 || MemberPassBox.Password.Length == 0)
        {
            ShowMemberError("Isi username dan password.");
            return;
        }
        MemberLoginButton.IsEnabled = false;
        try
        {
            var r = await _client.LoginMemberAsync(MemberUserBox.Text, MemberPassBox.Password);
            MemberPassBox.Password = "";
            if (r.Ok) { MemberError.Visibility = Visibility.Collapsed; MemberUserBox.Text = ""; return; } // saldo screen comes with the state
            ShowMemberError(r.Error ?? "Gagal masuk.");
            if (Regex.Match(r.Error ?? "", @"(\d+) detik") is { Success: true } m)
                _cooldownUntil = DateTime.UtcNow.AddSeconds(int.Parse(m.Groups[1].Value));
        }
        catch (Exception ex) { ShowMemberError(ex.Message); }
        finally { if (_cooldownUntil is null) MemberLoginButton.IsEnabled = true; }
    }

    private void MemberLogin_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) MemberLogin_Click(sender, e);
    }

    private void ShowMemberError(string message)
    {
        MemberError.Text = message;
        MemberError.Visibility = Visibility.Visible;
    }

    private void Forgot_Click(object sender, RoutedEventArgs e) => ForgotText.Visibility = Visibility.Visible;

    private void Register_Click(object sender, RoutedEventArgs e) => OpenRegister();

    private void OpenRegister()
    {
        LockPanel.Visibility = LoginPanel.Visibility = Visibility.Collapsed;
        RegisterPanel.Visibility = Visibility.Visible;
        _ = RegisterPanel.InitAsync(_client);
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
