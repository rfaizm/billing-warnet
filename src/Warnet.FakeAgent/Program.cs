// FakeAgent: pretends to be customer PCs, so the operator dashboard can be tested without real PCs.
// Each fake PC connects to the server, says Hello, and sends a heartbeat every 5 s.
//
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-24
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-10,15 --server http://localhost:5000
//
// Stop with Ctrl+C (the PCs go Offline on the dashboard after 15 s).
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

const string DevToken = "dev-agent-token"; // DEV ONLY. Real pairing = Alur 11.

var pcs = ParsePcs(Arg("--pcs") ?? "1-24");
var server = Arg("--server") ?? "http://localhost:5000";
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

Console.WriteLine($"FakeAgent: {pcs.Count} PC ke {server}. Ctrl+C untuk berhenti.");
await Task.WhenAll(pcs.Select(n => RunPcAsync(n, stop.Token)));
Console.WriteLine("FakeAgent berhenti.");

async Task RunPcAsync(int number, CancellationToken ct)
{
    var conn = new HubConnectionBuilder().WithUrl($"{server}/hubs/agent").WithAutomaticReconnect().Build();
    PcScreen? lastScreen = null;
    conn.On<PcStateDto>(nameof(IAgentClient.PcState), s =>
    {
        if (s.Screen == lastScreen) return;
        lastScreen = s.Screen;
        Console.WriteLine($"PC {number:00}: {s.Screen}" + (s.Screen == PcScreen.Locked ? "" : $" sisa {TimeSpan.FromSeconds(s.SecondsLeft)}"));
    });
    conn.On<int>(nameof(IAgentClient.ShowWarning), m => Console.WriteLine($"PC {number:00}: peringatan, sisa {m} menit"));
    conn.Reconnected += async _ => await HelloAsync();

    async Task HelloAsync()
    {
        var r = await conn.InvokeAsync<HelloResult>("Hello", new AgentHello(number, DevToken), ct);
        if (!r.Ok) Console.WriteLine($"PC {number:00}: ditolak: {r.Error}");
    }

    while (!ct.IsCancellationRequested)
    {
        try
        {
            if (conn.State == HubConnectionState.Disconnected)
            {
                await conn.StartAsync(ct);
                await HelloAsync();
                Console.WriteLine($"PC {number:00}: online");
            }
            if (conn.State == HubConnectionState.Connected) await conn.InvokeAsync("Heartbeat", ct);
        }
        catch (OperationCanceledException) { break; }
        catch (Exception ex) { Console.WriteLine($"PC {number:00}: belum terhubung ({ex.GetBaseException().Message})"); }

        try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { break; }
    }
    await conn.DisposeAsync();
}

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

// "1-10,15" -> 1..10 and 15
static List<int> ParsePcs(string text) =>
    text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .SelectMany(part => part.Split('-') is [var a, var b]
            ? Enumerable.Range(int.Parse(a), int.Parse(b) - int.Parse(a) + 1)
            : [int.Parse(part)])
        .Distinct().Order().ToList();
