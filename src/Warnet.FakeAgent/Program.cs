// Pretends to be N customer PCs, so the dashboard can be tested without real PCs (TRD section 16).
// Usage: dotnet run --project src/Warnet.FakeAgent -- --count 10 --server http://localhost:5000
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

var count = 10;
var server = "http://localhost:5000";
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--count") count = int.Parse(args[i + 1]);
    if (args[i] == "--server") server = args[i + 1].TrimEnd('/');
}

// Tokens are saved next to the program (bin folder, never committed),
// so after a restart the fake PCs connect again without pairing.
var tokenFile = Path.Combine(AppContext.BaseDirectory, "fake-tokens.json");
var tokens = File.Exists(tokenFile)
    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(tokenFile))!
    : new Dictionary<string, string>();
var tokenLock = new Lock();

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var http = new HttpClient { BaseAddress = new Uri(server) };

Console.WriteLine($"FakeAgent: {count} fake PCs -> {server}. Press Ctrl+C to stop.");
try
{
    await Task.WhenAll(Enumerable.Range(1, count).Select(i => RunPcAsync(i, stop.Token)));
}
catch (OperationCanceledException)
{
}
Console.WriteLine("Stopped.");

// One fake PC: pair if needed, then stay connected and send heartbeats.
async Task RunPcAsync(int number, CancellationToken ct)
{
    var name = $"FAKE-PC-{number:00}";
    while (true)
    {
        try
        {
            var token = GetToken(name) ?? await PairAsync(number, name, ct);
            SaveToken(name, token);
            await StayConnectedAsync(name, token, ct); // returns only when the token is refused
            Console.WriteLine($"{name}: server does not know my token, pairing again");
            SaveToken(name, null);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Console.WriteLine($"{name}: server not reachable ({e.GetType().Name}), retry in 5 s");
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}

// TRD section 7.1, steps 1, 2 and 5.
async Task<string> PairAsync(int number, string name, CancellationToken ct)
{
    while (true)
    {
        var code = Random.Shared.Next(0, 1_000_000).ToString("000000");
        var body = new PairingRequestBody(code, name, $"02-00-00-00-00-{number:X2}");
        var response = await http.PostAsJsonAsync("/api/pairing/request", body, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
            continue; // another PC has this code, pick a new one
        response.EnsureSuccessStatusCode();

        Console.WriteLine($"{name}: not paired. Code: {code}");
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            var status = await http.GetFromJsonAsync<PairingStatusResponse>($"/api/pairing/status?code={code}", ct);
            if (status!.Status == PairingStatus.Paired)
            {
                Console.WriteLine($"{name}: paired!");
                return status.Token!;
            }
            if (status.Status == PairingStatus.Unknown)
                break; // code expired or server restarted: make a new code
        }
    }
}

// TRD section 7.1 step 7, and heartbeat every 5 s (TD-06).
async Task StayConnectedAsync(string name, string token, CancellationToken ct)
{
    await using var hub = new HubConnectionBuilder()
        .WithUrl(server + AgentHubNames.Path, o => o.AccessTokenProvider = () => Task.FromResult<string?>(token))
        .Build();

    while (true)
    {
        if (hub.State == HubConnectionState.Disconnected)
        {
            try
            {
                await hub.StartAsync(ct);
                Console.WriteLine($"{name}: connected");
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
            {
                return;
            }
        }
        await hub.InvokeAsync(AgentHubNames.Heartbeat, new HeartbeatMessage(true, "fake-1.0"), ct);
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
    }
}

string? GetToken(string name)
{
    lock (tokenLock) return tokens.GetValueOrDefault(name);
}

void SaveToken(string name, string? token)
{
    lock (tokenLock)
    {
        if (token is null) tokens.Remove(name);
        else tokens[name] = token;
        File.WriteAllText(tokenFile, JsonSerializer.Serialize(tokens));
    }
}
