using System.Net.Http.Json;
using System.Text.Json;

namespace Warnet.Contracts;

// What the "PC BELUM TERDAFTAR" screen (PC-11) shows.
public sealed record PairingInfo(string Code, string MachineName, string Ip, DateTime ExpiresUtc);

// Alur 11: the PC's secret key, stored with DPAPI (this computer only) in agent.json. Never shown or logged.
public sealed class AgentKeyStore(string folder)
{
    private string FilePath => Path.Combine(folder, "agent.json");

    public string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            return doc.RootElement.TryGetProperty("token", out var t) ? Dpapi.Unprotect(t.GetString(), machine: true) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string token)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new { token = Dpapi.Protect(token, machine: true) }));
    }

    public void Clear()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (IOException) { }
    }
}

// Alur 11 pairing on the PC side (TRD 7.1): make a 6-digit code, tell the server, ask until the operator registered it.
// A new code every 10 minutes (or when the server says it is old). Used by the Windows service, the dev window
// (Agent.UI --unpaired) and FakeAgent.
// machineName: FakeAgent runs several "computers" on one machine, each with its own name.
public sealed class PairingClient(string serverUrl, string? machineName = null)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static TimeSpan CodeLifetime =>
        int.TryParse(Environment.GetEnvironmentVariable("WARNET_PAIR_CODE_SECONDS"), out var s) && s > 0 ? TimeSpan.FromSeconds(s) : TimeSpan.FromMinutes(10);

    private PairingInfo? _info;
    private string? _announced;
    public PairingInfo Info => _info ??= NewInfo();

    private PairingInfo NewInfo() =>
        new(System.Security.Cryptography.RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString(), machineName ?? Environment.MachineName, LocalIp(),
            DateTime.UtcNow + CodeLifetime);

    // One round: (re)announce the code and ask for the key. Returns the key once the operator registered this PC.
    public async Task<(string? Token, int? PcNumber)> TryOnceAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow >= Info.ExpiresUtc) _info = NewInfo();
        if (_announced != Info.Code)   // a new code is announced once (again only after a server restart)
        {
            var status = await (await Http.PostAsJsonAsync($"{serverUrl}/api/pairing/request", new PairingRequest(Info.Code, Info.MachineName), PipeProtocol.Json, ct))
                .Content.ReadFromJsonAsync<PairingStatus>(PipeProtocol.Json, ct);
            if (status?.Status == PairingStatus.Unknown) { _info = NewInfo(); return (null, null); }   // the same code exists elsewhere
            _announced = Info.Code;
        }
        var answer = await Http.GetFromJsonAsync<PairingStatus>($"{serverUrl}/api/pairing/status?code={Info.Code}", PipeProtocol.Json, ct);
        if (answer?.Status == PairingStatus.Paired && answer.Token is { Length: > 0 } token) return (token, answer.PcNumber);
        if (answer?.Status == PairingStatus.Expired) _info = NewInfo();
        else if (answer?.Status == PairingStatus.Unknown) _announced = null;   // the server restarted: tell it again
        return (null, null);
    }

    // This PC's LAN address (shown on PC-11 so the operator can tell the computers apart).
    public static string LocalIp()
    {
        foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                         && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                     .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count))
            foreach (var a in nic.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
                    return a.Address.ToString();
        return "-";
    }
}
