using System.Windows;
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Connection from this customer PC to the server (operator app).
// Connects, says Hello, sends a heartbeat every 5 s, and reconnects when the server is gone.
// All events are raised on the UI thread, so windows can use them directly.
// Alur 11 dev: keys != null = act like a real, unregistered PC (Agent.UI --unpaired): pair with a 6-digit code first,
// keep the key in a separate test folder. keys == null = the Debug dev token (--pc N), as before.
public sealed class AgentClient(string serverUrl, int pcNumber, AgentKeyStore? keys = null) : IAgentLink
{
#if DEBUG
    public const string DevToken = "dev-agent-token"; // DEV ONLY (Debug build). Real PCs pair with a 6-digit code (Alur 11).
#else
    public const string DevToken = "";               // Release: no dev token at all
#endif

    private readonly HubConnection _conn = new HubConnectionBuilder().WithUrl($"{serverUrl}/hubs/agent").Build();
    private readonly CancellationTokenSource _stop = new();

    public int PcNumber => pcNumber;
    public bool Connected { get; private set; }
    public PcStateDto? State { get; private set; }

    public event Action<bool>? ConnectionChanged;
    public event Action<PcStateDto>? StateChanged;
    public event Action<int>? Warning;
    public event Action<PurchaseCompletedDto>? PurchaseCompleted;
    public event Action<string>? PurchaseFailed;
    public event Action<AgentCommand>? CommandReceived;
    public event Action<PairingInfo?>? PairingChanged;
    private string? _token = keys?.Load();
    private readonly PairingClient _pairing = new(serverUrl);

    private DateTimeOffset _offUntil = DateTimeOffset.MinValue; // simulated restart / shutdown

    public void Start()
    {
        _conn.On<PcStateDto>(nameof(IAgentClient.PcState), s => Ui(() => { State = s; StateChanged?.Invoke(s); }));
        _conn.On<int>(nameof(IAgentClient.ShowWarning), m => Ui(() => Warning?.Invoke(m)));
        _conn.On<PurchaseCompletedDto>(nameof(IAgentClient.PurchaseCompleted), p => Ui(() => PurchaseCompleted?.Invoke(p)));
        _conn.On<string>(nameof(IAgentClient.PurchaseFailed), r => Ui(() => PurchaseFailed?.Invoke(r)));
        // DEV MODE (laptop): restart / shutdown are only SIMULATED (offline 12 s / 60 s). Nothing is restarted or closed.
        _conn.On<AgentCommand>(nameof(IAgentClient.Command), cmd =>
        {
            if (cmd == AgentCommand.Unpaired) { Forget(); _ = _conn.StopAsync(); return; }
            UiLog.Write($"Perintah {cmd} (dev: simulasi saja)");
            _offUntil = DateTimeOffset.UtcNow.AddSeconds(cmd == AgentCommand.Restart ? 12 : 60);
            Ui(() => CommandReceived?.Invoke(cmd));
            _ = _conn.StopAsync();
        });
        _conn.On<List<string>>(nameof(IAgentClient.Blocklist), list => UiLog.Write($"Daftar blokir: {string.Join(", ", list)} (dev: aplikasi di laptop tidak ditutup)"));
        _ = KeepConnectedAsync(_stop.Token);
    }

    // Every 5 s: connect if needed, then heartbeat.
    private async Task KeepConnectedAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow < _offUntil) { await Task.Delay(1000, ct); continue; }
                if (keys is not null && _token is null)
                {
                    Ui(() => PairingChanged?.Invoke(_pairing.Info));
                    var (token, _) = await _pairing.TryOnceAsync(ct);
                    if (token is null) { Ui(() => PairingChanged?.Invoke(_pairing.Info)); await Task.Delay(3000, ct); continue; }
                    keys.Save(token);
                    _token = token;
                    Ui(() => PairingChanged?.Invoke(null));
                }
                if (_conn.State == HubConnectionState.Disconnected)
                {
                    await _conn.StartAsync(ct);
                    var hello = await _conn.InvokeAsync<HelloResult>("Hello", new AgentHello(pcNumber, keys is null ? DevToken : "", null, _token, AppVersion.Text), ct);
                    if (!hello.Ok && hello.Error == "unpaired") { Forget(); await _conn.StopAsync(); continue; }
                    if (!hello.Ok) throw new InvalidOperationException(hello.Error);
                    Ui(() => { State = hello.State; if (hello.State is { } s) StateChanged?.Invoke(s); });
                }
                await _conn.InvokeAsync("Heartbeat", ct);
                SetConnected(true);
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                SetConnected(false);
                if (_conn.State != HubConnectionState.Disconnected) await _conn.StopAsync();
            }
            try { await Task.Delay(Connected ? 5000 : 3000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    public Task<LoginResult> LoginTicketAsync(string code, string pin) =>
        _conn.InvokeAsync<LoginResult>("LoginTicket", new TicketLogin(code, pin));
    public Task<List<HourPrice>> GetPricesAsync() => _conn.InvokeAsync<List<HourPrice>>("GetPrices");
    public Task<QuoteDto> QuoteAsync(int hours) => _conn.InvokeAsync<QuoteDto>("Quote", hours);
    public Task<PurchaseResult> RequestPurchaseAsync(int hours, PayMethod method) =>
        _conn.InvokeAsync<PurchaseResult>("RequestPurchase", new PurchaseRequest(hours, method));
    public Task CancelPurchaseAsync() => _conn.InvokeAsync("CancelPurchase");
    public Task LogoutAsync() => _conn.InvokeAsync("Logout");
    public Task SimulateQrisPaidAsync() => _conn.InvokeAsync("SimulateQrisPaid"); // DEV ONLY (Debug server)

    public Task<LoginResult> LoginMemberAsync(string username, string password) =>
        _conn.InvokeAsync<LoginResult>("LoginMember", new MemberLogin(username, password));
    public Task<LoginResult> ChangeMemberPasswordAsync(string password, string repeat) =>
        _conn.InvokeAsync<LoginResult>("ChangeMemberPassword", new ChangePasswordRequest(password, repeat));
    public Task<LoginResult> StartMemberSessionAsync() => _conn.InvokeAsync<LoginResult>("StartMemberSession");
    public Task LeaveMemberHomeAsync() => _conn.InvokeAsync("LeaveMemberHome");
    public Task<List<HourPrice>> GetRegisterPricesAsync() => _conn.InvokeAsync<List<HourPrice>>("GetRegisterPrices");
    public Task<PurchaseResult> RequestRegisterAsync(RegisterRequest request) =>
        _conn.InvokeAsync<PurchaseResult>("RequestRegister", request);
    public Task ReportAppsAsync(List<string> exeNames) => Task.CompletedTask; // dev: the laptop's apps are not sent

    public string ServerUrl => serverUrl;
    public Task<FoodMenuDto> GetFoodMenuAsync() => _conn.InvokeAsync<FoodMenuDto>("GetFoodMenu");
    public Task<FoodOrderResult> OrderFoodAsync(FoodOrderRequest request) => _conn.InvokeAsync<FoodOrderResult>("OrderFood", request);
    public Task CancelFoodAsync() => _conn.InvokeAsync("CancelFood");
    public Task SimulateFoodPaidAsync() => _conn.InvokeAsync("SimulateFoodPaid"); // DEV ONLY (Debug server)

    private void Forget()
    {
        UiLog.Write("Kunci PC tidak berlaku lagi (dilepas / diganti): daftar ulang.");
        keys?.Clear();
        _token = null;
        SetConnected(false);
    }

    private void SetConnected(bool value)
    {
        if (Connected == value) return;
        Connected = value;
        Ui(() => ConnectionChanged?.Invoke(value));
    }

    private static void Ui(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _conn.DisposeAsync();
    }
}
