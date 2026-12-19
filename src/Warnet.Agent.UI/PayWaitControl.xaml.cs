using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Shows the open payment of this PC: cash code (pay at the counter) or QRIS. Hidden when there is none.
public partial class PayWaitControl : UserControl
{
    private static readonly CultureInfo Id = new("id-ID");

    private IAgentLink? _link;
    private int? _shownQrPaymentId;

    public event Action? ContinueRequested;   // "Lanjut main dulu"
    public event Action<string>? Error;

    public PayWaitControl()
    {
        InitializeComponent();
#if !DEBUG
        SimulateButton.Visibility = Visibility.Collapsed;
#endif
    }

    public void Init(IAgentLink link, bool showContinue)
    {
        _link = link;
        ContinueButton.Visibility = showContinue ? Visibility.Visible : Visibility.Collapsed;
    }

    // Returns true when something is shown (then the caller hides its form).
    public bool Show(PendingOrderDto? order, QrisDto? qris)
    {
        OrderView.Visibility = order is null ? Visibility.Collapsed : Visibility.Visible;
        QrView.Visibility = order is null && qris is not null ? Visibility.Visible : Visibility.Collapsed;
        Visibility = order is null && qris is null ? Visibility.Collapsed : Visibility.Visible;

        if (order is not null)
        {
            OrderCodeText.Text = order.Code;
            OrderInfoText.Text = $"{order.Hours} jam · {Rp(order.Amount)}";
            OrderExpireText.Text = $"Berlaku {Left(order.ExpiresAtUtc)} lagi · menunggu kasir";
        }
        else if (qris is not null)
        {
            if (_shownQrPaymentId != qris.PaymentId) { QrImage.Source = MakeQr(qris.QrString); _shownQrPaymentId = qris.PaymentId; }
            QrAmountText.Text = Rp(qris.Amount);
            QrExpireText.Text = $"Berlaku {Left(qris.ExpiresAtUtc)} lagi · menunggu pembayaran";
        }
        else _shownQrPaymentId = null;
        return Visibility == Visibility.Visible;
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        try { await _link!.CancelPurchaseAsync(); Show(null, null); }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
    }

    private async void Simulate_Click(object sender, RoutedEventArgs e)
    {
        try { await _link!.SimulateQrisPaidAsync(); }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
    }

    private void Continue_Click(object sender, RoutedEventArgs e) => ContinueRequested?.Invoke();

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

    public static string Rp(long amount) => "Rp" + amount.ToString("N0", Id);
    private static string Left(DateTime utc) => TimeSpan.FromSeconds(Math.Max(0, (utc - DateTime.UtcNow).TotalSeconds)).ToString(@"mm\:ss");
}
