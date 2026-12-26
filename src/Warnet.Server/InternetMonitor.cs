using Microsoft.Extensions.Hosting;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Alur 10: is the internet up? Checked lightly in the background (every 20 s, 10 s while down), never on the UI thread.
// The check is a plain HEAD request to the payment gateway's address: no keys, no personal data.
// Down -> QRIS buttons are off ("QRIS tidak tersedia. Pakai tunai."), cash and sessions work as normal.
public sealed class InternetMonitor(MidtransOptions midtrans, TimeProvider time) : BackgroundService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private bool _online = true;
#if DEBUG
    private bool _devDown;
#endif

    public event Action<bool>? Changed;

    public bool Online =>
#if DEBUG
        !_devDown &&
#endif
        _online;

#if DEBUG
    // DEV ONLY (Debug build): pretend the internet is down (no network setting is touched).
    public bool DevDown
    {
        get => _devDown;
        set { _devDown = value; Changed?.Invoke(Online); }
    }
#endif

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var up = await CheckAsync(ct);
            if (up != _online)
            {
                _online = up;
                Changed?.Invoke(Online);
            }
            try { await Task.Delay(up ? TimeSpan.FromSeconds(20) : TimeSpan.FromSeconds(10), time, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<bool> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, midtrans.BaseUrl);
            using var response = await Http.SendAsync(request, ct);
            return true;   // any answer (even 404) means the internet works
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }
}
