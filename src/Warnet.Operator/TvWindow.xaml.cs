using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Core;
using Warnet.Server;

namespace Warnet.Operator;

// Alur 9 "Layar TV": the queue for customers, on a second monitor / TV. Read only, NEVER phone numbers
// (it only uses QueueSnapshot.Tv(), which has names and PC numbers). Each second only the clock and the countdown
// texts change; the columns are built again only when somebody joins, is called, or leaves.
public partial class TvWindow : Window
{
    private readonly QueueService _queue;
    private readonly SessionTicker _ticker;
    private string _shape = "";
    private readonly List<TextBlock> _countdowns = [];
    private int _ticks;
    private WindowState _stateBeforeFull = WindowState.Normal;

    public bool IsFullScreen { get; private set; }

    public TvWindow(IServiceProvider services)
    {
        InitializeComponent();
        _queue = services.GetRequiredService<QueueService>();
        _ticker = services.GetRequiredService<SessionTicker>();
        _ticker.Ticked += OnTicked;
        Closed += (_, _) => _ticker.Ticked -= OnTicked;
        KeyDown += OnKey;
        Loaded += async (_, _) => { Draw(); await LoadPromoAsync(); };
    }

    private void OnTicked() => Dispatcher.BeginInvoke(() =>
    {
        Draw();
        if (++_ticks % 300 == 0) _ = LoadPromoAsync();   // prices rarely change: every 5 minutes is enough
    });

    private async Task LoadPromoAsync()
    {
        try { PromoText.Text = await _queue.TvPromoAsync() ?? ""; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"TvWindow promo: {ex.Message}"); }
    }

    private void Draw()
    {
        ClockText.Text = Fmt.Time(DateTime.UtcNow);
        var columns = _queue.Snapshot.Tv();
        var shape = string.Join("|", columns.Select(c =>
            $"{c.ClassName}:{c.FreePcs}:{string.Join(",", c.Called.Select(x => x.Name + "@" + x.PcNumber))}:{string.Join(",", c.Waiting.Select(w => w.No + w.Name))}"));
        if (shape != _shape)
        {
            _shape = shape;
            Build(columns);
        }
        var called = columns.SelectMany(c => c.Called).ToList();
        for (var i = 0; i < _countdowns.Count && i < called.Count; i++)
            _countdowns[i].Text = $"PC {called[i].PcNumber:00} · {called[i].SecondsLeft / 60:00}:{called[i].SecondsLeft % 60:00}";
    }

    private static readonly Brush Muted = Brush("#7D8AA3"), Gold = Brush("#FFA515"), Green = Brush("#22C55E"), Line = Brush("#24304A");

    private void Build(IReadOnlyList<TvColumn> columns)
    {
        Columns.Children.Clear();
        _countdowns.Clear();
        foreach (var c in columns)
        {
            var color = Brush(c.Kind switch { SeatClass.Premium => "#FFC93C", SeatClass.Vip => "#C79BFA", _ => "#4FC3FF" });
            var stack = new StackPanel();
            var head = new DockPanel { LastChildFill = false };
            head.Children.Add(Text(c.ClassName.ToUpperInvariant(), 52, color, bold: true));
            var free = Text($"PC kosong: {c.FreePcs}", 28, c.FreePcs > 0 ? Green : Muted);
            free.VerticalAlignment = VerticalAlignment.Bottom;
            DockPanel.SetDock(free, Dock.Right);
            head.Children.Add(free);
            stack.Children.Add(head);

            foreach (var x in c.Called)
            {
                var box = new StackPanel();
                box.Children.Add(Text(x.Name, 60, Brushes.White, bold: true, wrap: true));
                box.Children.Add(Text("SILAKAN KE KASIR", 36, Gold, bold: true));
                var countdown = Text("", 36, Brushes.White, bold: true);
                _countdowns.Add(countdown);
                box.Children.Add(countdown);
                stack.Children.Add(new Border
                {
                    Child = box, Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(20, 14, 20, 14),
                    BorderBrush = Gold, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(14),
                    Background = Brush("#1FFFA515"),
                    Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xA5, 0x15), BlurRadius = 30, ShadowDepth = 0, Opacity = 0.6 }
                });
            }

            var rows = QueueSnapshot.TvRows(c.Called.Count);
            foreach (var w in c.Waiting.Take(rows))
            {
                var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                var no = Text($"#{w.No}", 46, Muted, bold: true);
                no.Width = 90;
                row.Children.Add(no);
                row.Children.Add(Text(w.Name, 46, Brushes.White, bold: true, wrap: true));
                stack.Children.Add(new Border { Child = row, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8) });
            }
            if (c.Waiting.Count > rows) stack.Children.Add(Text($"+{c.Waiting.Count - rows} orang lagi", 30, Muted, margin: 14));
            if (c.Called.Count == 0 && c.Waiting.Count == 0)
                stack.Children.Add(Text(c.FreePcs > 0 ? "Langsung main, tanpa antre." : "Belum ada antrean.", 34, Muted, margin: 28, wrap: true));

            Columns.Children.Add(new Border
            {
                Child = stack, Margin = new Thickness(12, 0, 12, 0), Padding = new Thickness(26, 20, 26, 20),
                BorderBrush = color, BorderThickness = new Thickness(1, 8, 1, 1), CornerRadius = new CornerRadius(16),
                Background = Brush("#CC151C2E")
            });
        }
    }

    private static TextBlock Text(string text, double size, Brush color, bool bold = false, bool wrap = false, double margin = 0) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontFamily = new FontFamily("Rajdhani, Segoe UI"),
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, margin, 0, 0)
    };

    private static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // ---- full screen: F11 or the button; Esc leaves full screen ----

    private void FullButton_Click(object sender, RoutedEventArgs e) => SetFullScreen(!IsFullScreen);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11) SetFullScreen(!IsFullScreen);
        else if (e.Key == Key.Escape && IsFullScreen) SetFullScreen(false);
    }

    public void SetFullScreen(bool on)
    {
        if (on == IsFullScreen) return;
        IsFullScreen = on;
        if (on)
        {
            _stateBeforeFull = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            WindowState = WindowState.Normal;   // needed to cover the taskbar
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFull;
        }
        FullButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }
}
