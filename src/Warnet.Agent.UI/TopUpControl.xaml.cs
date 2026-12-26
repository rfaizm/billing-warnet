using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// "Tambah Waktu" (guest / ticket / member) and "Beli paket" (member saldo screen):
// choose hours, then pay with QRIS on this screen or cash at the counter.
// Members also get the 100 h package. The server checks everything again.
public partial class TopUpControl : UserControl
{
    private static readonly CultureInfo Id = new("id-ID");

    private IAgentLink _client = null!;
    private int _hours = 1;
    private QuoteDto? _quote;
    private bool _busy;

    public event Action? CloseRequested;

    public TopUpControl()
    {
        InitializeComponent();
        Wait.ContinueRequested += () => CloseRequested?.Invoke();
        Wait.Error += ShowError;
    }

    // inGrace = on the "WAKTU KAMU HABIS" screen: no "Batal", no "Lanjut main dulu".
    // cancelText = text of the left button ("Batal", or "Kembali" on the saldo screen).
    public async Task InitAsync(IAgentLink client, bool inGrace, string cancelText = "Batal")
    {
        _client = client;
        CancelButton.Content = cancelText;
        CancelButton.Visibility = inGrace ? Visibility.Collapsed : Visibility.Visible;
        Wait.Init(client, showContinue: !inGrace && client.State?.Screen != PcScreen.MemberHome);

        if (client.State is { Member: { } m } s)
        {
            MemberChip.Visibility = Visibility.Visible;
            MemberChipText.Text = $"Member {m.Username} · PC {s.PcNumber:00} {s.ClassName}";
            BigPackageNote.Visibility = Visibility.Collapsed;
        }
        try
        {
            BuildQuickButtons(await client.GetPricesAsync());
            await SelectAsync(1);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        Sync(client.State);
    }

    // Called with every state from the server (each second).
    public void Sync(PcStateDto? s)
    {
        var waiting = Wait.Show(s?.PendingOrder, s?.OpenQris);
        PickerView.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        // Alur 10: internet down / no keys.
        QrisButton.IsEnabled = s?.QrisOff != true;
        QrisButton.Content = s?.QrisOff == true ? "QRIS tidak tersedia. Pakai tunai." : "Bayar QRIS";
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        Wait.Show(null, null);
        PickerView.Visibility = Visibility.Visible;
    }

    private void BuildQuickButtons(List<HourPrice> prices)
    {
        QuickGrid.Children.Clear();
        foreach (var p in prices)
        {
            var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            if (p.IsPackage)
                content.Children.Add(new Border
                {
                    Background = (Brush)FindResource("Gold"), CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock { Text = "PAKET", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.Black }
                });
            content.Children.Add(new TextBlock { Text = $"{p.Hours} jam", FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = PayWaitControl.Rp(p.Price), FontSize = 12, Opacity = .75, HorizontalAlignment = HorizontalAlignment.Center });

            var button = new Wpf.Ui.Controls.Button
            {
                Content = content, Tag = p.Hours, Height = 72, Margin = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            button.Click += async (_, _) => await SelectAsync(p.Hours);
            QuickGrid.Children.Add(button);
        }
    }

    private async Task SelectAsync(int hours)
    {
        _hours = hours == 100 ? 100 : Math.Clamp(hours, 1, 30);
        var shown = _hours.ToString();
        if (HoursBox.Text != shown) HoursBox.Text = shown;
        foreach (Wpf.Ui.Controls.Button b in QuickGrid.Children)
            b.Appearance = (int)b.Tag == _hours ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        MinusButton.IsEnabled = _hours is > 1 and <= 30;
        PlusButton.IsEnabled = _hours < 30;

        try
        {
            var q = await _client.QuoteAsync(_hours);
            if (q.Hours != _hours) return; // a newer choice is already on screen
            _quote = q;
            BreakdownText.Text = q.Breakdown;
            ValidText.Text = q.EndsToday ? $"⚠ {Short(q.ExpiresAtUtc)} (hangus akhir hari)" : Short(q.ExpiresAtUtc);
            ValidText.Foreground = (Brush)FindResource(q.EndsToday ? "Orange" : "Silver");
            TotalText.Text = PayWaitControl.Rp(q.Price);
            HintBox.Visibility = q.HintHours is null ? Visibility.Collapsed : Visibility.Visible;
            if (q.HintHours is { } h)
            {
                HintText.Text = $"Paket {h} jam cuma {PayWaitControl.Rp(q.HintPrice!.Value)} — lebih murah";
                HintButton.Content = $"Ganti ke {h} jam";
                HintButton.Tag = h;
            }
            ErrorText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async Task BuyAsync(PayMethod method)
    {
        if (_busy || _quote is null) return;
        _busy = true;
        try
        {
            var r = await _client.RequestPurchaseAsync(_hours, method);
            if (!r.Ok) { ShowError(r.Error ?? "Gagal."); return; }
            Sync(_client.State is { } s ? s with { PendingOrder = r.Order, OpenQris = r.Qris } : null);
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { _busy = false; }
    }

    private static string Short(DateTime utc) => utc.ToLocalTime().ToString("ddd dd MMM HH':'mm", Id);

    // ---- buttons and keys ----
    private async void Minus_Click(object sender, RoutedEventArgs e) => await SelectAsync(_hours - 1);
    private async void Plus_Click(object sender, RoutedEventArgs e) => await SelectAsync(_hours == 100 ? 30 : _hours + 1);
    private async void Hint_Click(object sender, RoutedEventArgs e) => await SelectAsync((int)HintButton.Tag);
    private async void Qris_Click(object sender, RoutedEventArgs e) => await BuyAsync(PayMethod.Qris);
    private async void Cash_Click(object sender, RoutedEventArgs e) => await BuyAsync(PayMethod.Cash);
    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    private async void HoursBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_client is null || !int.TryParse(HoursBox.Text, out var h) || h == _hours) return;
        await SelectAsync(h);
    }

    private async void HoursBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Add or Key.OemPlus) { e.Handled = true; await SelectAsync(_hours + 1); }
        if (e.Key is Key.Down or Key.Subtract or Key.OemMinus) { e.Handled = true; await SelectAsync(_hours - 1); }
    }
}
