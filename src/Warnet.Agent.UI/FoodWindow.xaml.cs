using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Alur 8 "Pesan Makanan" on the customer PC. The server decides prices and stock; this window only shows them.
public partial class FoodWindow : Window
{
    private static readonly CultureInfo Id = new("id-ID");
    private static readonly string[] Tabs = ["Semua", "Makanan", "Minuman", "Snack"];

    private readonly IAgentLink _link;
    private readonly Dictionary<int, int> _cart = [];   // productId -> qty
    private List<FoodMenuItemDto> _menu = [];
    private string _tab = "Semua";
    private int? _shownQr;

    public FoodWindow(IAgentLink link)
    {
        InitializeComponent();
        _link = link;
#if !DEBUG
        SimulateButton.Visibility = Visibility.Collapsed;
#endif
        foreach (var t in Tabs)
        {
            var b = new Wpf.Ui.Controls.Button { Content = t, Margin = new Thickness(0, 0, 8, 0), Tag = t };
            b.Click += (_, _) => { _tab = t; DrawTabs(); DrawMenu(); };
            TabsPanel.Children.Add(b);
        }
        DrawTabs();
        Loaded += async (_, _) => await LoadAsync();
    }

    public async Task LoadAsync()
    {
        try
        {
            var m = await _link.GetFoodMenuAsync();
            _menu = m.Items;
            BlockedText.Text = m.Reason ?? "";
            BlockedText.Visibility = m.Enabled ? Visibility.Collapsed : Visibility.Visible;
            PayButton.IsEnabled = m.Enabled;
            // Drop what is not available any more.
            foreach (var id in _cart.Keys.ToList())
                if (_menu.FirstOrDefault(x => x.ProductId == id) is not { } item || item.Available == 0) _cart.Remove(id);
                else if (_cart[id] > item.Available) _cart[id] = item.Available;
            DrawMenu();
            DrawCart();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    // State every second: food QR open -> show it; gone -> back to the cart.
    public void Sync(PcStateDto s)
    {
        if (s.FoodQris is { } q) ShowQr(q);
        else if (_shownQr is not null) { _shownQr = null; ShowCart(); }
        if (s.FoodQris is { } open) QrExpireText.Text = $"Berlaku {TimeLeft(open.ExpiresAtUtc)} lagi";
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        ShowCart();
    }

    private void DrawTabs()
    {
        foreach (Wpf.Ui.Controls.Button b in TabsPanel.Children)
            b.Appearance = (string)b.Tag == _tab ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
    }

    private void DrawMenu()
    {
        MenuPanel.Children.Clear();
        var q = SearchBox.Text.Trim();
        foreach (var m in _menu.Where(m => _tab == "Semua" || m.Category == _tab)
                     .Where(m => q.Length == 0 || m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            MenuPanel.Children.Add(Card(m));
        if (MenuPanel.Children.Count == 0)
            MenuPanel.Children.Add(new TextBlock { Text = "Tidak ada menu yang cocok.", Foreground = Res("Muted") });
    }

    private Border Card(FoodMenuItemDto m)
    {
        var soldOut = m.Available <= 0;
        var photo = PhotoBox(m, 134, 90, 36);
        if (soldOut || m.Low)
            photo.Children.Add(new Border
            {
                Background = Res(soldOut ? "Muted" : "Gold"), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = soldOut ? "HABIS" : $"Sisa {m.Available}", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.Black }
            });
        var add = new Wpf.Ui.Controls.Button { Content = _cart.TryGetValue(m.ProductId, out var n) ? $"+ Tambah ({n})" : "+ Tambah", IsEnabled = !soldOut, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
        add.Click += (_, _) => Change(m, 1);
        var panel = new StackPanel();
        panel.Children.Add(photo);
        panel.Children.Add(new TextBlock { Text = m.Name, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(new TextBlock { Text = Rp(m.Price), Foreground = Res("Gold"), FontWeight = FontWeights.Bold });
        panel.Children.Add(add);
        return new Border
        {
            Width = 150, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(8), CornerRadius = new CornerRadius(10),
            Background = Res("Card"), BorderBrush = Res(n > 0 ? "Blue" : "Line"), BorderThickness = new Thickness(1),
            Opacity = soldOut ? 0.5 : 1, Child = panel
        };
    }

    private void DrawCart()
    {
        CartPanel.Children.Clear();
        if (_cart.Count == 0) CartPanel.Children.Add(new TextBlock { Text = "Belum ada pesanan. Klik \"+ Tambah\".", Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap });
        foreach (var (id, qty) in _cart)
        {
            var m = _menu.First(x => x.ProductId == id);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var minus = new Wpf.Ui.Controls.Button { Content = "−", Width = 32 };
            minus.Click += (_, _) => Change(m, -1);
            var plus = new Wpf.Ui.Controls.Button { Content = "+", Width = 32 };
            plus.Click += (_, _) => Change(m, 1);
            var qtyPanel = new StackPanel { Orientation = Orientation.Horizontal };
            qtyPanel.Children.Add(minus);
            qtyPanel.Children.Add(new TextBlock { Text = qty.ToString(), Foreground = Brushes.White, Width = 26, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            qtyPanel.Children.Add(plus);
            DockPanel.SetDock(qtyPanel, Dock.Right);
            row.Children.Add(qtyPanel);
            var thumb = PhotoBox(m, 36, 36, 18, small: true);
            thumb.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(thumb, Dock.Left);
            row.Children.Add(thumb);
            row.Children.Add(new TextBlock { Text = $"{m.Name}\n{Rp(m.Price * qty)}", Foreground = Res("Silver"), TextWrapping = TextWrapping.Wrap });
            CartPanel.Children.Add(row);
        }
        TotalText.Text = Rp(_cart.Sum(kv => _menu.First(x => x.ProductId == kv.Key).Price * kv.Value));
    }

    private void Change(FoodMenuItemDto m, int delta)
    {
        var next = _cart.GetValueOrDefault(m.ProductId) + delta;
        if (next > m.Available) { ErrorText.Text = $"Stok {m.Name} tinggal {m.Available}."; ErrorText.Visibility = Visibility.Visible; return; }
        ErrorText.Visibility = Visibility.Collapsed;
        if (next <= 0) _cart.Remove(m.ProductId); else _cart[m.ProductId] = next;
        DrawMenu();
        DrawCart();
    }

    private async void Pay_Click(object sender, RoutedEventArgs e)
    {
        if (_cart.Count == 0) { ShowError("Keranjang masih kosong."); return; }
        PayButton.IsEnabled = false;
        try
        {
            var r = await _link.OrderFoodAsync(new FoodOrderRequest(_cart.Select(kv => new FoodCartLineDto(kv.Key, kv.Value)).ToList(), NoteBox.Text));
            if (r.Ok && r.Qris is { } q) ShowQr(q);
            else { ShowError(r.Error ?? "Gagal membuat QRIS."); await LoadAsync(); }
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { PayButton.IsEnabled = true; }
    }

    private void ShowQr(QrisDto q)
    {
        if (_shownQr == q.PaymentId) return;
        _shownQr = q.PaymentId;
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(q.QrString, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var img = new BitmapImage();
        img.BeginInit();
        img.StreamSource = new MemoryStream(png);
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        QrImage.Source = img;
        QrAmountText.Text = Rp(q.Amount);
        QrExpireText.Text = $"Berlaku {TimeLeft(q.ExpiresAtUtc)} lagi";
        ErrorText.Visibility = Visibility.Collapsed;
        CartView.Visibility = Visibility.Collapsed;
        QrView.Visibility = Visibility.Visible;
    }

    private void ShowCart()
    {
        QrView.Visibility = Visibility.Collapsed;
        CartView.Visibility = Visibility.Visible;
    }

    private async void CancelQr_Click(object sender, RoutedEventArgs e)
    {
        try { await _link.CancelFoodAsync(); } catch { /* not connected */ }
        _shownQr = null;
        ShowCart();   // the cart stays
        await LoadAsync();
    }

    private async void Simulate_Click(object sender, RoutedEventArgs e)
    {
        try { await _link.SimulateFoodPaidAsync(); } catch (Exception ex) { ShowError(ex.Message); }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => DrawMenu();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // Product photo from the Operator's server: cover crop, centred, rounded. No photo / cannot load -> the icon.
    // A new photo has a new file name (URL), so the old one is never shown from the cache.
    private Grid PhotoBox(FoodMenuItemDto m, double width, double height, double iconSize, bool small = false)
    {
        var box = new Grid
        {
            Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x28, 0x40)),
            Clip = new RectangleGeometry(new Rect(0, 0, width, height), 8, 8)
        };
        var icon = new TextBlock { Text = Emoji(m.Category), FontSize = iconSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        box.Children.Add(icon);
        if (m.PhotoUrl is null) return box;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(_link.ServerUrl.TrimEnd('/') + (small ? m.PhotoUrl.Replace("/photos/", "/photos/t/") : m.PhotoUrl));   // cart: the small copy
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = small ? 96 : 320;   // decode only what is shown (card 134 px, cart 36 px)
            bmp.EndInit();
            var img = new Image { Source = bmp, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = m.Name };
            void Fail() { box.Children.Remove(img); icon.Visibility = Visibility.Visible; }
            bmp.DownloadFailed += (_, _) => Fail();
            bmp.DecodeFailed += (_, _) => Fail();
            img.ImageFailed += (_, _) => Fail();
            bmp.DownloadCompleted += (_, _) => icon.Visibility = Visibility.Collapsed;
            if (!bmp.IsDownloading) icon.Visibility = Visibility.Collapsed;
            box.Children.Add(img);
        }
        catch { /* bad URL: keep the icon */ }
        return box;
    }

    private static string Emoji(string category) => category switch { "Makanan" => "🍜", "Minuman" => "🥤", _ => "🍟" };
    private static string Rp(long amount) => "Rp" + amount.ToString("N0", Id);
    private static string TimeLeft(DateTime expiresUtc)
    {
        var left = expiresUtc - DateTime.UtcNow;
        return left <= TimeSpan.Zero ? "0:00" : $"{(int)left.TotalMinutes}:{left.Seconds:00}";
    }
    private Brush Res(string key) => (Brush)FindResource(key);
}
