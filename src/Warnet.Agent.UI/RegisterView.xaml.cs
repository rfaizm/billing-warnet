using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// "Daftar member" on the lock screen. Only 10 h / 100 h can be chosen (5 h is shown greyed out).
public partial class RegisterView : UserControl
{
    private IAgentLink _link = null!;
    private List<HourPrice> _prices = [];
    private int? _hours;
    private bool _busy;

    public event Action? BackRequested;

    public RegisterView()
    {
        InitializeComponent();
        Wait.Error += ShowError;
    }

    public async Task InitAsync(IAgentLink link)
    {
        _link = link;
        Wait.Init(link, showContinue: false);
        PcText.Text = link.State is { } s ? $"PC {s.PcNumber:00} · kelas {s.ClassName}" : "";
        try
        {
            _prices = await link.GetRegisterPricesAsync();
            BuildCards();
            Select(_prices.FirstOrDefault(p => p.Hours == 10)?.Hours);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        UsernameBox.Focus();
    }

    // Registration waiting for payment (cash code / QRIS) comes with the lock screen state.
    public void Sync(PcStateDto s)
    {
        var waiting = Wait.Show(s.PendingOrder, s.OpenQris);
        FormView.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        QrisButton.IsEnabled = !s.QrisOff;   // Alur 10
        QrisButton.Content = s.QrisOff ? "QRIS TIDAK TERSEDIA. PAKAI TUNAI." : "BAYAR QRIS";
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        Wait.Show(null, null);
        FormView.Visibility = Visibility.Visible;
    }

    public void Clear()
    {
        UsernameBox.Text = "";
        PasswordBox1.Password = PasswordBox2.Password = "";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void BuildCards()
    {
        PackageGrid.Children.Clear();
        foreach (var p in _prices)
        {
            var allowed = p.Hours is 10 or 100;
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = $"{p.Hours} Jam", FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = PayWaitControl.Rp(p.Price), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock
            {
                Text = allowed ? $"berlaku {p.Validity}" : "Tidak bisa untuk daftar",   // Alur 11: from Pengaturan → Harga
                FontSize = 11, Opacity = .7, HorizontalAlignment = HorizontalAlignment.Center
            });
            var card = new Wpf.Ui.Controls.Button
            {
                Content = content, Tag = p.Hours, Height = 84, Margin = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = allowed
            };
            card.Click += (_, _) => Select(p.Hours);
            PackageGrid.Children.Add(card);
        }
    }

    private void Select(int? hours)
    {
        _hours = hours;
        foreach (Wpf.Ui.Controls.Button b in PackageGrid.Children)
            b.Appearance = (int)b.Tag == hours ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        TotalText.Text = _prices.FirstOrDefault(p => p.Hours == hours) is { } price ? PayWaitControl.Rp(price.Price) : "";
    }

    private async Task PayAsync(PayMethod method)
    {
        if (_busy || _hours is not { } hours) return;
        _busy = true;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var r = await _link.RequestRegisterAsync(new RegisterRequest(UsernameBox.Text, PasswordBox1.Password, PasswordBox2.Password, hours, method));
            if (!r.Ok) { ShowError(r.Error ?? "Gagal."); return; }
            Wait.Show(r.Order, r.Qris);
            FormView.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { _busy = false; }
    }

    private async void Qris_Click(object sender, RoutedEventArgs e) => await PayAsync(PayMethod.Qris);
    private async void Cash_Click(object sender, RoutedEventArgs e) => await PayAsync(PayMethod.Cash);
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
}
