// FakeAgent: pretends to be customer PCs, so the operator dashboard can be tested without real PCs.
// Each fake PC connects to the server, says Hello, and sends a heartbeat every 5 s.
//
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-24
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-10,15 --server http://localhost:5000
//
// Stop with Ctrl+C (the PCs go Offline on the dashboard after 15 s).
//
// Alur 6: each fake PC reports a few running apps, closes blocked apps, and acts out
// Restart (offline ~12 s, then back) and Matikan (off; "power button" pressed again after 60 s).
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

const string DevToken = "dev-agent-token"; // DEV ONLY. Real pairing = Alur 11.
string[][] appSets =
[
    ["valorant.exe", "discord.exe", "chrome.exe"], ["mobilelegends.exe", "spotify.exe"], ["dota2.exe", "discord.exe"],
    ["genshinimpact.exe"], ["pubg.exe", "chrome.exe", "steam.exe"]
];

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
    var apps = appSets[number % appSets.Length].ToList();
    var blocked = new HashSet<string>();
    var offUntil = DateTimeOffset.MinValue;   // restarting / switched off: no connection until then

    void ApplyBlocklist(IEnumerable<string> names)
    {
        lock (apps)
        {
            blocked = [.. names];
            foreach (var app in apps.Where(blocked.Contains).ToList())
            {
                apps.Remove(app);
                Console.WriteLine($"PC {number:00}: {app} ditutup (diblokir)");
            }
        }
    }

    conn.On<List<string>>(nameof(IAgentClient.Blocklist), ApplyBlocklist);
    conn.On<AgentCommand>(nameof(IAgentClient.Command), cmd =>
    {
        var seconds = cmd == AgentCommand.Restart ? 12 : 60;
        offUntil = DateTimeOffset.UtcNow.AddSeconds(seconds);
        Console.WriteLine(cmd == AgentCommand.Restart
            ? $"PC {number:00}: RESTART (simulasi, hidup lagi ~{seconds} dtk)"
            : $"PC {number:00}: DIMATIKAN operator (simulasi, dinyalakan lagi setelah {seconds} dtk)");
        lock (apps) apps.Clear();
        _ = conn.StopAsync();
        return Task.CompletedTask;
    });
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
        if (r.Blocklist is { } list) ApplyBlocklist(list);
    }

    while (!ct.IsCancellationRequested)
    {
        try
        {
            if (DateTimeOffset.UtcNow < offUntil) { /* restarting / off */ }
            else
            {
                if (conn.State == HubConnectionState.Disconnected)
                {
                    lock (apps) if (apps.Count == 0) apps.AddRange(appSets[number % appSets.Length].Where(a => !blocked.Contains(a)));
                    await conn.StartAsync(ct);
                    await HelloAsync();
                    Console.WriteLine($"PC {number:00}: online");
                }
                if (conn.State == HubConnectionState.Connected)
                {
                    await conn.InvokeAsync("Heartbeat", ct);
                    List<string> now;
                    lock (apps) now = [.. apps];
                    await conn.InvokeAsync("ReportApps", now, ct);
                }
            }
        }
        catch (OperationCanceledException) { break; }
        catch (Exception ex) { Console.WriteLine($"PC {number:00}: belum terhubung ({ex.GetBaseException().Message})"); }

        try { await Task.Delay(TimeSpan.FromSeconds(DateTimeOffset.UtcNow < offUntil ? 1 : 5), ct); } catch (OperationCanceledException) { break; }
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
