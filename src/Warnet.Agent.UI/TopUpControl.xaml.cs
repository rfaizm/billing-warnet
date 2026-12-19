using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// "Tambah Waktu": choose hours (1-30), then pay with QRIS on this screen or cash at the counter.
// The server checks everything again (price, 100h not allowed, ...). This screen only shows.
public partial class TopUpControl : UserControl
{
    private static readonly CultureInfo Id = new("id-ID");

    private AgentClient _client = null!;
    private int _hours = 1;
    private QuoteDto? _quote;
    private int? _shownQrPaymentId;
    private bool _busy;

    public event Action? CloseRequested;

    public TopUpControl()
    {
        InitializeComponent();
#if !DEBUG
        SimulateButton.Visibility = Visibility.Collapsed;
#endif
    }

    // inGrace = shown on the "WAKTU KAMU HABIS" screen: no "Batal", no "Lanjut main dulu".
    public async Task InitAsync(AgentClient client, bool inGrace)
    {
        _client = client;
        CancelButton.Visibility = inGrace ? Visibility.Collapsed : Visibility.Visible;
        ContinueButton.Visibility = inGrace ? Visibility.Collapsed : Visibility.Visible;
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
        if (s?.PendingOrder is { } o)
        {
            Show(OrderView);
            OrderCodeText.Text = o.Code;
            OrderInfoText.Text = $"{o.Hours} jam · {Rp(o.Amount)}";
            OrderExpireText.Text = $"Berlaku {Left(o.ExpiresAtUtc)} lagi · menunggu kasir";
        }
        else if (s?.OpenQris is { } q)
        {
            Show(QrView);
            if (_shownQrPaymentId != q.PaymentId) { QrImage.Source = MakeQr(q.QrString); _shownQrPaymentId = q.PaymentId; }
            QrAmountText.Text = Rp(q.Amount);
            QrExpireText.Text = $"Berlaku {Left(q.ExpiresAtUtc)} lagi · menunggu pembayaran";
        }
        else Show(PickerView);
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        Show(PickerView);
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
            content.Children.Add(new TextBlock { Text = Rp(p.Price), FontSize = 12, Opacity = .75, HorizontalAlignment = HorizontalAlignment.Center });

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
        _hours = Math.Clamp(hours, 1, 30);
        if (HoursBox.Text != _hours.ToString()) HoursBox.Text = _hours.ToString();
        foreach (Wpf.Ui.Controls.Button b in QuickGrid.Children)
            b.Appearance = (int)b.Tag == _hours ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        MinusButton.IsEnabled = _hours > 1;
        PlusButton.IsEnabled = _hours < 30;

        try
        {
            var q = await _client.QuoteAsync(_hours);
            if (q.Hours != _hours) return; // a newer choice is already on screen
            _quote = q;
            BreakdownText.Text = q.Breakdown;
            ValidText.Text = q.EndsToday ? $"⚠ {Short(q.ExpiresAtUtc)} (hangus akhir hari)" : Short(q.ExpiresAtUtc);
            ValidText.Foreground = (Brush)FindResource(q.EndsToday ? "Orange" : "Silver");
            TotalText.Text = Rp(q.Price);
            HintBox.Visibility = q.HintHours is null ? Visibility.Collapsed : Visibility.Visible;
            if (q.HintHours is { } h)
            {
                HintText.Text = $"Paket {h} jam cuma {Rp(q.HintPrice!.Value)} — lebih murah";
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

    private void Show(FrameworkElement view)
    {
        PickerView.Visibility = view == PickerView ? Visibility.Visible : Visibility.Collapsed;
        OrderView.Visibility = view == OrderView ? Visibility.Visible : Visibility.Collapsed;
        QrView.Visibility = view == QrView ? Visibility.Visible : Visibility.Collapsed;
        if (view != QrView) _shownQrPaymentId = null;
    }

    private static ImageSource MakeQr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(new PngByteQRCode(data).GetGraphic(10));
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        return image;
    }

    private static string Rp(long amount) => "Rp" + amount.ToString("N0", Id);
    private static string Short(DateTime utc) => utc.ToLocalTime().ToString("ddd dd MMM HH':'mm", Id);
    private static string Left(DateTime utc) => TimeSpan.FromSeconds(Math.Max(0, (utc - DateTime.UtcNow).TotalSeconds)).ToString(@"mm\:ss");

    // ---- buttons and keys ----
    private async void Minus_Click(object sender, RoutedEventArgs e) => await SelectAsync(_hours - 1);
    private async void Plus_Click(object sender, RoutedEventArgs e) => await SelectAsync(_hours + 1);
    private async void Hint_Click(object sender, RoutedEventArgs e) => await SelectAsync((int)HintButton.Tag);
    private async void Qris_Click(object sender, RoutedEventArgs e) => await BuyAsync(PayMethod.Qris);
    private async void Cash_Click(object sender, RoutedEventArgs e) => await BuyAsync(PayMethod.Cash);
    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void Continue_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private async void CancelOrder_Click(object sender, RoutedEventArgs e)
    {
        try { await _client.CancelPurchaseAsync(); Show(PickerView); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void Simulate_Click(object sender, RoutedEventArgs e)
    {
        try { await _client.SimulateQrisPaidAsync(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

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
