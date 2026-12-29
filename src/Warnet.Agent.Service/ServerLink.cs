using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Warnet.Contracts;

namespace Warnet.Agent.Service;

// Connection to the server. The service does not understand the messages: it passes calls from the
// lock screen to the hub, and hub events back to the lock screen (as JSON).
public sealed class ServerLink(IConfiguration config, AppBlocker blocker) : BackgroundService
{
#if DEBUG
    public const string DevToken = "dev-agent-token"; // DEV ONLY (Debug build). Real PCs pair with a 6-digit code (Alur 11).
#else
    public const string DevToken = "";               // Release: no dev token at all
#endif
    private static readonly string[] HubEvents =
        [nameof(IAgentClient.PcState), nameof(IAgentClient.ShowWarning), nameof(IAgentClient.PurchaseCompleted), nameof(IAgentClient.PurchaseFailed),
         nameof(IAgentClient.Command)];


    private readonly int _pcNumber = int.TryParse(config["pc"], out var n) ? n : 1;
    // Alur 11: the key from pairing lives in C:\ProgramData\Warnet\agent.json (DPAPI, this computer only).
    // Release: always paired. Debug: the dev token (--pc N) unless "--pair true" (test pairing in Windows Sandbox).
    private readonly AgentKeyStore _keys = new(config["data"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Warnet"));
#if DEBUG
    private readonly bool _paired = config["pair"] == "true";
#else
    private readonly bool _paired = true;
#endif
    private string? _token;
    public PipeMessage? LastPairing { get; private set; }   // the PC-11 screen, sent to the lock screen when it (re)connects
    private HubConnection? _conn;
    private DateTimeOffset _offUntil = DateTimeOffset.MinValue;   // simulated restart / shutdown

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
                Message?.Invoke(msg);   // the lock screen shows it
                if (name == nameof(IAgentClient.Command)) OnCommand(((JsonElement)args[0]!).Deserialize<AgentCommand>(PipeProtocol.Json));
                return Task.CompletedTask;
            });
        _conn.On<List<string>>(nameof(IAgentClient.Blocklist), list => blocker.SetBlocked(list));
        if (_paired) _token = _keys.Load();
        var pairing = new PairingClient(server);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow < _offUntil) { await Task.Delay(1000, ct); continue; }
                if (_paired && _token is null)
                {
                    // Not registered yet: show the code on the lock screen and wait for the operator.
                    SetPairing(pairing.Info);
                    var (token, number) = await pairing.TryOnceAsync(ct);
                    SetPairing(pairing.Info);
                    if (token is not null)
                    {
                        _keys.Save(token);
                        _token = token;
                        SetPairing(null);
                        FileLog.Write($"Terdaftar sebagai PC {number:00}.");
                    }
                    else { await Task.Delay(3000, ct); continue; }
                }
                if (_conn.State == HubConnectionState.Disconnected)
                {
                    await _conn.StartAsync(ct);
                    var hello = await _conn.InvokeAsync<HelloResult>("Hello", new AgentHello(_pcNumber, _paired ? "" : DevToken, WiredMac(), _token, AppVersion.Text), ct);
                    if (!hello.Ok && hello.Error == "unpaired") { Forget(); await _conn.StopAsync(); continue; }
                    if (!hello.Ok) throw new InvalidOperationException(hello.Error);
                    FileLog.Write(_paired ? $"Terhubung ke {server} (PC terdaftar)." : $"Terhubung ke {server} sebagai PC {_pcNumber:00} (dev).");
                    if (hello.Blocklist is { } list) blocker.SetBlocked(list);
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

    // Alur 6: restart / shut down this PC. Both are SIMULATED (offline 12 s / 60 s, then back), also in Windows Sandbox:
    // a real restart or shutdown inside Windows Sandbox ends the Sandbox ("connection to the sandbox was lost").
    // ponytail: real "shutdown /r" and "/s" for real customer PCs come with the installer (Alur 11).
    private static bool IsInstalledCustomerPc()
    {
        string? marker = null;
        try { if (File.Exists(AgentInstallRules.MarkerPath)) marker = File.ReadAllText(AgentInstallRules.MarkerPath); } catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return AgentInstallRules.IsInstalledCustomerPc(marker, Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService());
    }

    // Released ("Lepas") or replaced by another computer: forget the key, show "PC BELUM TERDAFTAR" again.
    private void Forget()
    {
        FileLog.Write("Kunci PC tidak berlaku lagi (dilepas / diganti). Kembali ke pendaftaran.");
        _keys.Clear();
        _token = null;
        SetConnected(false);
    }

    private void SetPairing(PairingInfo? info)
    {
        LastPairing = new PipeMessage("pairing", Result: info is null ? null : PipeProtocol.ToJson(info));
        Message?.Invoke(LastPairing);
    }

    private void OnCommand(AgentCommand cmd)
    {
        if (cmd == AgentCommand.Unpaired) { if (_paired) { Forget(); _ = _conn?.StopAsync(); } return; }
        // Alur 11: a PC installed by WarnetAgentSetup (marker + Windows service) really restarts / shuts down.
        if (IsInstalledCustomerPc())
        {
            FileLog.Write($"{cmd} dari operator: PC sungguhan, Windows {(cmd == AgentCommand.Restart ? "restart" : "dimatikan")} dalam 5 detik.");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe",
                cmd == AgentCommand.Restart ? "/r /t 5 /c \"Restart dari kasir\"" : "/s /t 5 /c \"Dimatikan dari kasir\"") { CreateNoWindow = true, UseShellExecute = false });
            _ = _conn?.StopAsync();
            return;
        }
        var seconds = cmd == AgentCommand.Restart ? 12 : 60;
        FileLog.Write($"{cmd} dari operator: putus dari server {seconds} detik (simulasi).");
        _offUntil = DateTimeOffset.UtcNow.AddSeconds(seconds);
        _ = _conn?.StopAsync();
    }

    // Alur 6d "Nyalakan PC": MAC of the wired (Ethernet) adapter that is up, e.g. "AA-BB-CC-DD-EE-FF". null if none.
    private static string? WiredMac()
    {
        var nic = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet
                && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up);
        var bytes = nic?.GetPhysicalAddress().GetAddressBytes();
        return bytes is { Length: 6 } ? string.Join("-", bytes.Select(b => b.ToString("X2"))) : null;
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
