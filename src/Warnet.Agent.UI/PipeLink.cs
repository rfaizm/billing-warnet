using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Kiosk mode: talk to the Windows Service on this PC through the named pipe.
// The service holds the server connection; this window only shows things.
public sealed class PipeLink(int pcNumber, string serverUrl) : IAgentLink
{
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<PipeMessage>> _waiting = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private StreamWriter? _writer;
    private int _nextId;

    public int PcNumber => State?.PcNumber ?? pcNumber;
    public bool Connected { get; private set; }
    public PcStateDto? State { get; private set; }

    public event Action<bool>? ConnectionChanged;
    public event Action<PcStateDto>? StateChanged;
    public event Action<int>? Warning;
    public event Action<PurchaseCompletedDto>? PurchaseCompleted;
    public event Action<string>? PurchaseFailed;
    public event Action<AgentCommand>? CommandReceived;
    public event Action<PairingInfo?>? PairingChanged;

    public void Start() => _ = RunAsync(_stop.Token);

    // Connect to the service pipe; if it breaks, try again.
    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", PipeProtocol.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(3000, ct);
                using var reader = new StreamReader(pipe);
                _writer = new StreamWriter(pipe) { AutoFlush = false };
                while (await PipeProtocol.ReadAsync(reader, ct) is { } msg) Handle(msg);
            }
            catch (OperationCanceledException) { break; }
            catch { /* service not running yet / pipe closed */ }

            _writer = null;
            SetConnected(false);
            foreach (var w in _waiting.Values) w.TrySetException(new IOException("Layanan PC tidak berjalan."));
            _waiting.Clear();
            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    private void Handle(PipeMessage msg)
    {
        switch (msg.Kind)
        {
            case "result":
                if (_waiting.TryRemove(msg.Id, out var w)) w.TrySetResult(msg);
                break;
            case "connection":
                SetConnected(msg.Connected);
                break;
            case "pairing":   // Alur 11: the service is not registered yet (or was released)
                var info = PipeProtocol.FromJson<PairingInfo>(msg.Result);
                Ui(() => PairingChanged?.Invoke(info));
                break;
            case "event":
                var arg = msg.Args is [var a, ..] ? a : (JsonElement?)null;
                Ui(() =>
                {
                    switch (msg.Method)
                    {
                        case nameof(IAgentClient.PcState):
                            State = PipeProtocol.FromJson<PcStateDto>(arg);
                            if (State is { } s) StateChanged?.Invoke(s);
                            break;
                        case nameof(IAgentClient.ShowWarning): Warning?.Invoke(PipeProtocol.FromJson<int>(arg)); break;
                        case nameof(IAgentClient.PurchaseCompleted): PurchaseCompleted?.Invoke(PipeProtocol.FromJson<PurchaseCompletedDto>(arg)!); break;
                        case nameof(IAgentClient.PurchaseFailed): PurchaseFailed?.Invoke(PipeProtocol.FromJson<string>(arg) ?? ""); break;
                        case nameof(IAgentClient.Command): CommandReceived?.Invoke(PipeProtocol.FromJson<AgentCommand>(arg)); break;
                    }
                });
                break;
        }
    }

    // Ask the service to call a hub method and wait for the answer.
    private async Task<T?> CallAsync<T>(string method, params object[] args)
    {
        var writer = _writer ?? throw new IOException("Layanan PC tidak berjalan.");
        var id = Interlocked.Increment(ref _nextId);
        var answer = new TaskCompletionSource<PipeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;

        await _writeLock.WaitAsync();
        try { await PipeProtocol.WriteAsync(writer, new PipeMessage("call", id, method, args.Select(PipeProtocol.ToJson).ToArray())); }
        finally { _writeLock.Release(); }

        var result = await answer.Task.WaitAsync(TimeSpan.FromSeconds(20));
        if (result.Error is not null) throw new InvalidOperationException(result.Error);
        return PipeProtocol.FromJson<T>(result.Result);
    }

    private Task CallAsync(string method) => CallAsync<object>(method);

    public async Task<LoginResult> LoginTicketAsync(string code, string pin) =>
        (await CallAsync<LoginResult>("LoginTicket", new TicketLogin(code, pin)))!;
    public async Task<List<HourPrice>> GetPricesAsync() => (await CallAsync<List<HourPrice>>("GetPrices"))!;
    public async Task<QuoteDto> QuoteAsync(int hours) => (await CallAsync<QuoteDto>("Quote", hours))!;
    public async Task<PurchaseResult> RequestPurchaseAsync(int hours, PayMethod method) =>
        (await CallAsync<PurchaseResult>("RequestPurchase", new PurchaseRequest(hours, method)))!;
    public Task CancelPurchaseAsync() => CallAsync("CancelPurchase");
    public Task LogoutAsync() => CallAsync("Logout");
    public Task SimulateQrisPaidAsync() => CallAsync("SimulateQrisPaid");

    public async Task<LoginResult> LoginMemberAsync(string username, string password) =>
        (await CallAsync<LoginResult>("LoginMember", new MemberLogin(username, password)))!;
    public async Task<LoginResult> ChangeMemberPasswordAsync(string password, string repeat) =>
        (await CallAsync<LoginResult>("ChangeMemberPassword", new ChangePasswordRequest(password, repeat)))!;
    public async Task<LoginResult> StartMemberSessionAsync() => (await CallAsync<LoginResult>("StartMemberSession"))!;
    public Task LeaveMemberHomeAsync() => CallAsync("LeaveMemberHome");
    public async Task<List<HourPrice>> GetRegisterPricesAsync() => (await CallAsync<List<HourPrice>>("GetRegisterPrices"))!;
    public async Task<PurchaseResult> RequestRegisterAsync(RegisterRequest request) =>
        (await CallAsync<PurchaseResult>("RequestRegister", request))!;
    public Task ReportAppsAsync(List<string> exeNames) => CallAsync<object>("ReportApps", exeNames);

    public string ServerUrl => serverUrl;
    public async Task<FoodMenuDto> GetFoodMenuAsync() => (await CallAsync<FoodMenuDto>("GetFoodMenu"))!;
    public async Task<FoodOrderResult> OrderFoodAsync(FoodOrderRequest request) => (await CallAsync<FoodOrderResult>("OrderFood", request))!;
    public Task CancelFoodAsync() => CallAsync("CancelFood");
    public Task SimulateFoodPaidAsync() => CallAsync("SimulateFoodPaid");

    private void SetConnected(bool value)
    {
        if (Connected == value) return;
        Connected = value;
        Ui(() => ConnectionChanged?.Invoke(value));
    }

    private static void Ui(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    public ValueTask DisposeAsync()
    {
        _stop.Cancel();
        return ValueTask.CompletedTask;
    }
}
