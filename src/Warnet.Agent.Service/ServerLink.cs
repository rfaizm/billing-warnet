using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

namespace Warnet.Agent.Service;

// Connection to the server. The service does not understand the messages: it passes calls from the
// lock screen to the hub, and hub events back to the lock screen (as JSON).
public sealed class ServerLink(IConfiguration config) : BackgroundService
{
    public const string DevToken = "dev-agent-token"; // DEV ONLY. Real pairing with a 6-digit code = Alur 11.
    private static readonly string[] HubEvents =
        [nameof(IAgentClient.PcState), nameof(IAgentClient.ShowWarning), nameof(IAgentClient.PurchaseCompleted), nameof(IAgentClient.PurchaseFailed)];

    private readonly int _pcNumber = int.TryParse(config["pc"], out var n) ? n : 1;
    private HubConnection? _conn;

    public bool Connected { get; private set; }
    public PipeMessage? LastState { get; private set; }  // sent to the lock screen when it (re)connects

    public event Action<PipeMessage>? Message;           // events + connection changes for the lock screen

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var server = config["server"] ?? "http://localhost:5000";
        _conn = new HubConnectionBuilder().WithUrl($"{server}/hubs/agent").Build();
        foreach (var name in HubEvents)
            _conn.On(name, [typeof(JsonElement)], args =>
            {
                var msg = new PipeMessage("event", Method: name, Args: [(JsonElement)args[0]!]);
                if (name == nameof(IAgentClient.PcState)) LastState = msg;
                Message?.Invoke(msg);
                return Task.CompletedTask;
            });

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_conn.State == HubConnectionState.Disconnected)
                {
                    await _conn.StartAsync(ct);
                    var hello = await _conn.InvokeAsync<HelloResult>("Hello", new AgentHello(_pcNumber, DevToken), ct);
                    if (!hello.Ok) throw new InvalidOperationException(hello.Error);
                    FileLog.Write($"Terhubung ke {server} sebagai PC {_pcNumber:00}.");
                    if (hello.State is { } s)
                    {
                        LastState = new PipeMessage("event", Method: nameof(IAgentClient.PcState), Args: [PipeProtocol.ToJson(s)]);
                        Message?.Invoke(LastState);
                    }
                }
                await _conn.InvokeAsync("Heartbeat", ct);
                SetConnected(true);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (Connected) FileLog.Write($"Putus dari server: {ex.GetBaseException().Message}");
                else FileLog.Write($"Belum bisa ke {server}: {ex.GetBaseException().Message}");
                SetConnected(false);
                if (_conn.State != HubConnectionState.Disconnected) await _conn.StopAsync();
            }
            try { await Task.Delay(Connected ? 5000 : 3000, ct); } catch (OperationCanceledException) { break; }
        }
        await _conn.DisposeAsync();
    }

    // A call from the lock screen, e.g. "LoginTicket" with its arguments.
    public async Task<JsonElement?> CallAsync(string method, JsonElement[] args)
    {
        if (_conn is not { State: HubConnectionState.Connected }) throw new InvalidOperationException("Server tidak terhubung.");
        var result = await _conn.InvokeCoreAsync(method, typeof(JsonElement), args.Cast<object>().ToArray());
        return result as JsonElement?;
    }

    private void SetConnected(bool value)
    {
        if (Connected == value) return;
        Connected = value;
        Message?.Invoke(new PipeMessage("connection", Connected: value));
    }
}
