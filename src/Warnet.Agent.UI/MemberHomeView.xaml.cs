using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Saldo screen of a member ("HALO, NANDA"), with "Ganti password" when the operator reset it.
public partial class MemberHomeView : UserControl
{
    private static readonly CultureInfo Id = new("id-ID");

    private IAgentLink _link = null!;
    private TopUpControl? _buy;

    public MemberHomeView() => InitializeComponent();

    public void Init(IAgentLink link) => _link = link;

    // "65 j 20 m"
    public static string Hm(long minutes) => $"{minutes / 60} j {minutes % 60:00} m";

    public void Show(PcStateDto s)
    {
        if (s.Member is not { } m) return;
        ChangePasswordView.Visibility = m.MustChangePassword ? Visibility.Visible : Visibility.Collapsed;
        // Alur 12: an account from Data Awal (password from the slip) the very first time.
        ChangePasswordText.Text = m.FirstLogin
            ? "Selamat datang! Ini pertama kali kamu masuk. Buat password baru dulu (minimal 4 karakter); password dari kertas kasir tidak dipakai lagi."
            : "Password kamu baru di-reset kasir. Buat password baru dulu (minimal 4 karakter).";
        SaldoView.Visibility = m.MustChangePassword ? Visibility.Collapsed : Visibility.Visible;

        HelloText.Text = $"HALO, {m.Username.ToUpperInvariant()}";
        ClassLabel.Text = $"SALDO {m.ClassName.ToUpperInvariant()} (PC {s.PcNumber:00})";
        BalanceText.Text = Hm(m.ClassMinutes);
        StartButton.IsEnabled = m.ClassMinutes > 0;
        PackagesTitle.Text = $"PAKET AKTIF {m.ClassName.ToUpperInvariant()}";
        PackageList.ItemsSource = m.Batches.Select(b => new
        {
            Name = b.PackageName,
            Left = $"sisa {Hm(b.MinutesLeft)}",
            Expires = $"hangus {b.ExpiresAtUtc.ToLocalTime().ToString("ddd dd MMM HH':'mm", Id)}",
            FirstVisibility = b.UsedFirst ? Visibility.Visible : Visibility.Collapsed
        }).ToList();

        var others = string.Join(", ", m.OtherClasses.Select(c => $"{c.ClassName} {Hm(c.Minutes)}"));
        OthersText.Text = others.Length == 0 ? "" : $"Saldo kelas lain: {others} (hanya bisa dipakai di PC kelas itu).";
        ZeroBox.Visibility = m.ClassMinutes == 0 ? Visibility.Visible : Visibility.Collapsed;
        ZeroText.Text = $"Saldo {m.ClassName} kamu 0. Beli paket dulu, atau main di PC kelas lain kalau punya saldo di sana. Jam tidak bisa pindah kelas.";

        _buy?.Sync(s);
    }

    public void ShowSuccess(string message)
    {
        CloseBuy();
        SuccessText.Text = message;
        SuccessText.Visibility = Visibility.Visible;
    }

    public void ShowError(string message)
    {
        if (_buy is not null) { _buy.ShowError(message); return; }
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    // Back to the lock screen: forget the half-done buy panel.
    public void Reset()
    {
        CloseBuy();
        SuccessText.Visibility = ErrorText.Visibility = ChangeError.Visibility = Visibility.Collapsed;
        NewPassword.Password = RepeatPassword.Password = "";
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var r = await _link.StartMemberSessionAsync();
            if (!r.Ok) ShowError(r.Error ?? "Gagal.");
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void Buy_Click(object sender, RoutedEventArgs e)
    {
        SuccessText.Visibility = ErrorText.Visibility = Visibility.Collapsed;
        if (_buy is not null) return;
        _buy = new TopUpControl();
        _buy.CloseRequested += CloseBuy;
        BuyHost.Content = _buy;
        BuyHost.Visibility = Visibility.Visible;
        PackagesView.Visibility = Visibility.Collapsed;
        await _buy.InitAsync(_link, inGrace: false, cancelText: "Kembali");
    }

    private void CloseBuy()
    {
        _buy = null;
        BuyHost.Content = null;
        BuyHost.Visibility = Visibility.Collapsed;
        PackagesView.Visibility = Visibility.Visible;
    }

    private async void Leave_Click(object sender, RoutedEventArgs e)
    {
        try { await _link.LeaveMemberHomeAsync(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void SavePassword_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var r = await _link.ChangeMemberPasswordAsync(NewPassword.Password, RepeatPassword.Password);
            ChangeError.Text = r.Error ?? "";
            ChangeError.Visibility = r.Ok ? Visibility.Collapsed : Visibility.Visible;
            if (r.Ok) NewPassword.Password = RepeatPassword.Password = "";
        }
        catch (Exception ex) { ChangeError.Text = ex.Message; ChangeError.Visibility = Visibility.Visible; }
    }
}
