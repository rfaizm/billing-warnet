using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Small box while playing: time left, ticket, cash order, warnings, "+ Tambah Waktu", "Keluar".
public partial class WidgetWindow : Window
{
    private static readonly CultureInfo Id = new("id-ID");

    private readonly IAgentLink _client;
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private PcStateDto? _state;

    public event Action? TopUpRequested;
    public event Action? FoodRequested;   // Alur 8

    public WidgetWindow(IAgentLink client)
    {
        InitializeComponent();
        _client = client;
        _bannerTimer.Tick += (_, _) => { Banner.Visibility = Visibility.Collapsed; _bannerTimer.Stop(); };
        Loaded += (_, _) => MoveToCorner();
        SizeChanged += (_, _) => MoveToCorner();
    }

    public void Update(PcStateDto s)
    {
        _state = s;
        WhoText.Text = s.Member is { } m ? m.Username : s.TicketCode is { } code ? $"Tiket {code}" : "Tamu (tanpa tiket)";
        PcText.Text = $"PC {s.PcNumber:00} · {s.ClassName}";
        TimeText.Text = $"{s.SecondsLeft / 3600:00}:{s.SecondsLeft / 60 % 60:00}:{s.SecondsLeft % 60:00}"; // 65 h -> "65:19:58"
        // orange at 10 minutes or less, red at 1 minute or less
        TimeText.Foreground = (Brush)FindResource(s.SecondsLeft <= 60 ? "Red" : s.SecondsLeft <= 600 ? "Orange" : "Silver");

        OrderBox.Visibility = s.PendingOrder is null ? Visibility.Collapsed : Visibility.Visible;
        if (s.PendingOrder is { } o) OrderText.Text = $"Pesanan {o.Code} menunggu di kasir ({o.Hours} jam, Rp{o.Amount.ToString("N0", Id)})";

        // Alur 8: latest food order of this PC.
        FoodBox.Visibility = s.Food is null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Food is { } f) FoodText.Text = $"🍜 {f.No} · {f.Status}{(f.Done ? "" : " · akan diantar")}\n{f.Items}";
    }

    // 10 / 5 / 1 minute warning: banner + bring the box to the front.
    public void ShowWarning(int minutes) =>
        ShowBanner($"Sisa waktu {minutes} menit! Tambah waktu supaya tidak terputus.", isWarning: true);

    public void ShowBanner(string text, bool isWarning)
    {
        BannerText.Text = text;
        Banner.Background = (Brush)FindResource(isWarning ? "Orange" : "Green");
        Banner.Visibility = Visibility.Visible;
        _bannerTimer.Stop();
        _bannerTimer.Start();
        if (IsVisible) Activate();
    }

    private void TopUp_Click(object sender, RoutedEventArgs e) => TopUpRequested?.Invoke();
    private void Food_Click(object sender, RoutedEventArgs e) => FoodRequested?.Invoke();

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        var s = _state;
        var text = s?.Member is not null
            ? "Sisa waktu tetap tersimpan di akun member kamu (paket yang paling cepat hangus dipakai duluan).\n\nKeluar sekarang?"
            : s?.TicketCode is not null
            ? $"Sisa waktu tetap tersimpan di tiket, bisa login lagi sampai {s.TicketValidUntilUtc?.ToLocalTime().ToString("ddd dd MMM HH':'mm", Id)}.\n\nKeluar sekarang?"
            : "PERHATIAN: sesi ini tanpa tiket. Sisa waktu akan HILANG.\n\nKeluar sekarang?";
        var icon = s?.TicketCode is null && s?.Member is null ? MessageBoxImage.Warning : MessageBoxImage.Question;
        if (MessageBox.Show(this, text, "Keluar", MessageBoxButton.YesNo, icon) != MessageBoxResult.Yes) return;
        try { await _client.LogoutAsync(); }
        catch (Exception ex) { ShowBanner(ex.Message, isWarning: true); }
    }

    // Drag the box with the mouse.
    private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void MoveToCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }
}
