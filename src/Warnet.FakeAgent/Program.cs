// FakeAgent: pretends to be customer PCs, so the operator dashboard can be tested without real PCs.
// Each fake PC connects to the server, says Hello, and sends a heartbeat every 5 s.
//
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-24
//   dotnet run --project src/Warnet.FakeAgent -- --pcs 1-10,15 --server http://localhost:5000
//
// Stop with Ctrl+C (the PCs go Offline on the dashboard after 15 s).
//
// Alur 6: each fake PC reports a few running apps, closes blocked apps, and acts out
// Restart (offline ~12 s, then back) and Matikan (off until "NYALAKAN PC" in the operator app).
//
// Alur 6d "Nyalakan PC": each fake PC has a fake MAC (02-00-00-00-00-NN). A switched-off fake PC asks the server
// (DEV endpoint) whether a wake signal was sent, then comes back ~15 s later. A real Wake-on-LAN packet cannot reach it.
//   --off 7,8          start these PCs switched off
//   --never-wake 7     these PCs never turn on (test "PC tidak merespons" / "Tidak menyala" after 3 minutes)
//
// Alur 8: type in this window while it runs (the PC must be playing):
//   makan 7      PC 07 orders 1 of the first food in stock and pays it (QRIS simulation, Debug server)
//   makan 7 qr   PC 07 orders but does NOT pay: the QR stays open (stock is held, until it expires)
//
// Alur 10 (koneksi putus): pretend a LAN cable is pulled out / plugged in again (no heartbeat, connection closed):
//   putus 7      putus 1-6      sambung 7      sambung semua
//
// Alur 11 (pendaftaran PC): act like a NEW, unregistered PC. It prints a 6-digit code; type that code in the operator
// app (Pengaturan -> PC). Then it connects with its own key (in memory only), like a real paired PC.
//   baru         one new PC       baru 3       three new PCs
//   --pcs none   start with no dev PCs at all (a new installation: only "baru" PCs)
using Microsoft.AspNetCore.SignalR.Client;
using System.Net.Http.Json;
using Warnet.Contracts;

const string DevToken = "dev-agent-token"; // DEV ONLY. Real pairing = Alur 11.
string[][] appSets =
[
    ["valorant.exe", "discord.exe", "chrome.exe"], ["mobilelegends.exe", "spotify.exe"], ["dota2.exe", "discord.exe"],
    ["genshinimpact.exe"], ["pubg.exe", "chrome.exe", "steam.exe"]
];

var pcs = Arg("--pcs") == "none" ? [] : ParsePcs(Arg("--pcs") ?? "1-24");
var server = Arg("--server") ?? "http://localhost:5000";
var startOff = Arg("--off") is { } offList ? ParsePcs(offList).ToHashSet() : [];
var neverWake = Arg("--never-wake") is { } nwList ? ParsePcs(nwList).ToHashSet() : [];
using var http = new HttpClient { BaseAddress = new Uri(server), Timeout = TimeSpan.FromSeconds(5) };
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

Console.WriteLine($"FakeAgent: {pcs.Count} PC ke {server}. Ctrl+C untuk berhenti. Ketik \"makan 7\" untuk pesan makanan dari PC 07.");
var conns = new System.Collections.Concurrent.ConcurrentDictionary<int, HubConnection>();
var cut = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();   // Alur 10: "cable out"
_ = Task.Run(async () =>
{
    while (Console.ReadLine() is { } line)
    {
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["baru", ..])
        {
            var howMany = parts.Length > 1 && int.TryParse(parts[1], out var hm) ? Math.Clamp(hm, 1, 10) : 1;
            for (var k = 0; k < howMany; k++) _ = RunNewPcAsync(stop.Token);
            continue;
        }
        if (parts is ["putus", var cutList])
        {
            foreach (var n2 in ParsePcs(cutList).Where(pcs.Contains)) { cut[n2] = true; Console.WriteLine($"PC {n2:00}: kabel dicabut (simulasi)"); }
            continue;
        }
        if (parts is ["sambung", var joinList])
        {
            foreach (var n2 in joinList == "semua" ? cut.Keys.ToList() : ParsePcs(joinList)) if (cut.TryRemove(n2, out _)) Console.WriteLine($"PC {n2:00}: kabel dicolok lagi");
            continue;
        }
        if (parts is not ["makan", var pcText, ..] || !int.TryParse(pcText, out var n)) { if (line.Trim().Length > 0) Console.WriteLine("Perintah: makan <nomor PC> [qr] · putus <PC> · sambung <PC | semua> · baru [jumlah]"); continue; }
        if (!conns.TryGetValue(n, out var c) || c.State != HubConnectionState.Connected) { Console.WriteLine($"PC {n:00} tidak terhubung."); continue; }
        try
        {
            var menu = await c.InvokeAsync<FoodMenuDto>("GetFoodMenu");
            if (!menu.Enabled) { Console.WriteLine($"PC {n:00}: {menu.Reason}"); continue; }
            var item = menu.Items.FirstOrDefault(i => i.Available > 0);
            if (item is null) { Console.WriteLine($"PC {n:00}: semua menu habis."); continue; }
            var r = await c.InvokeAsync<FoodOrderResult>("OrderFood", new FoodOrderRequest([new FoodCartLineDto(item.ProductId, 1)], "pesanan tes FakeAgent"));
            if (!r.Ok) { Console.WriteLine($"PC {n:00}: {r.Error}"); continue; }
            Console.WriteLine($"PC {n:00}: pesan {item.Name}, QRIS Rp{r.Qris!.Amount:N0}");
            if (parts.Length > 2 && parts[2] == "qr") continue;
            await c.InvokeAsync("SimulateFoodPaid");
        }
        catch (Exception ex) { Console.WriteLine($"PC {n:00}: gagal ({ex.GetBaseException().Message})"); }
    }
});

await Task.WhenAll(pcs.Select(n => RunPcAsync(n, stop.Token)));
if (pcs.Count == 0) try { await Task.Delay(Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { }   // --pcs none: wait for "baru"
Console.WriteLine("FakeAgent berhenti.");

async Task RunPcAsync(int number, CancellationToken ct)
{
    var conn = new HubConnectionBuilder().WithUrl($"{server}/hubs/agent").WithAutomaticReconnect().Build();
    conns[number] = conn;
    PcScreen? lastScreen = null;
    var apps = appSets[number % appSets.Length].ToList();
    var blocked = new HashSet<string>();
    var offUntil = DateTimeOffset.MinValue;   // restarting: no connection until then
    var off = startOff.Contains(number);      // switched off: no connection until woken
    var mac = $"02-00-00-00-00-{number:X2}";
    if (off) Console.WriteLine($"PC {number:00}: mati (MAC {mac})");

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
        if (cmd == AgentCommand.Restart)
        {
            offUntil = DateTimeOffset.UtcNow.AddSeconds(12);
            Console.WriteLine($"PC {number:00}: RESTART (simulasi, hidup lagi ~12 dtk)");
        }
        else
        {
            off = true;
            Console.WriteLine($"PC {number:00}: DIMATIKAN operator (simulasi). Nyalakan dari aplikasi operator (NYALAKAN PC).");
        }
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
    conn.On<PurchaseCompletedDto>(nameof(IAgentClient.PurchaseCompleted), p => { if (p.Message is { } msg) Console.WriteLine($"PC {number:00}: {msg}"); });
    conn.On<string>(nameof(IAgentClient.PurchaseFailed), r => Console.WriteLine($"PC {number:00}: {r}"));
    conn.Reconnected += async _ => await HelloAsync();

    async Task HelloAsync()
    {
        var r = await conn.InvokeAsync<HelloResult>("Hello", new AgentHello(number, DevToken, mac, null, AppVersion.Text), ct);
        if (!r.Ok) Console.WriteLine($"PC {number:00}: ditolak: {r.Error}");
        if (r.Blocklist is { } list) ApplyBlocklist(list);
    }

    while (!ct.IsCancellationRequested)
    {
        try
        {
            if (off)
            {
                // Switched off: was a Wake-on-LAN signal sent to my MAC? (DEV simulation of the network card)
                if (await http.GetFromJsonAsync<bool>($"/api/dev/woken/{mac}", ct))
                {
                    if (neverWake.Contains(number)) Console.WriteLine($"PC {number:00}: sinyal nyala diterima, tapi PC tidak menyala (simulasi --never-wake)");
                    else
                    {
                        Console.WriteLine($"PC {number:00}: sinyal nyala diterima, Windows menyala ~15 dtk");
                        off = false;
                        offUntil = DateTimeOffset.UtcNow.AddSeconds(15);
                    }
                }
            }
            else if (DateTimeOffset.UtcNow < offUntil) { /* restarting / booting */ }
            else if (cut.ContainsKey(number))
            {
                if (conn.State != HubConnectionState.Disconnected) await conn.StopAsync();   // cable out: nothing reaches the server
            }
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

        try { await Task.Delay(TimeSpan.FromSeconds(off ? 3 : DateTimeOffset.UtcNow < offUntil ? 1 : 5), ct); } catch (OperationCanceledException) { break; }
    }
    await conn.DisposeAsync();
}

// Alur 11: a new PC that pairs with a 6-digit code, then stays online with its own key (kept in memory only).
async Task RunNewPcAsync(CancellationToken ct)
{
    var name = $"FAKE-{Random.Shared.Next(1000, 9999)}";
    var pairing = new PairingClient(server, name);
    string? shown = null, token = null;
    int? number = null;
    while (!ct.IsCancellationRequested && token is null)
    {
        try
        {
            if (shown != pairing.Info.Code)
            {
                shown = pairing.Info.Code;
                Console.WriteLine($"{name}: BELUM TERDAFTAR · kode {shown} (berlaku {PairingClient.CodeLifetime.TotalMinutes:0.#} menit)");
            }
            (token, number) = await pairing.TryOnceAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Console.WriteLine($"{name}: server belum bisa ({ex.GetBaseException().Message})"); }
        if (token is null) await Task.Delay(3000, ct);
    }
    if (token is null) return;
    Console.WriteLine($"{name}: terdaftar sebagai PC {number:00}");
    var conn = new HubConnectionBuilder().WithUrl($"{server}/hubs/agent").Build();
    var released = false;
    conn.On<AgentCommand>(nameof(IAgentClient.Command), cmd => { if (cmd == AgentCommand.Unpaired) released = true; return Task.CompletedTask; });
    conn.On<PcStateDto>(nameof(IAgentClient.PcState), _ => Task.CompletedTask);
    while (!ct.IsCancellationRequested && !released)
    {
        try
        {
            if (conn.State == HubConnectionState.Disconnected)
            {
                await conn.StartAsync(ct);
                var hello = await conn.InvokeAsync<HelloResult>("Hello", new AgentHello(number ?? 0, "", null, token, AppVersion.Text), ct);
                if (!hello.Ok) { Console.WriteLine($"{name} (PC {number:00}): ditolak ({hello.Error}). Kunci tidak berlaku lagi."); break; }
                Console.WriteLine($"{name} (PC {number:00}): online dengan kuncinya sendiri");
            }
            await conn.InvokeAsync("Heartbeat", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Console.WriteLine($"{name}: putus ({ex.GetBaseException().Message})"); }
        try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { break; }
    }
    if (released) Console.WriteLine($"{name} (PC {number:00}): dilepas operator. Ketik \"baru\" untuk mendaftar lagi.");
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
