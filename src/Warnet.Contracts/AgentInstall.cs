using System.Net;
using System.Text.Json;

namespace Warnet.Contracts;

// Alur 11 part 2 (WarnetAgentSetup): the rules of the customer-PC setup that do not touch Windows, so they can be tested.
// The Windows side (user, auto-login, LSA, hive, service) is in Warnet.Agent.Service\Setup.
public static class AgentInstallRules
{
    public const string KioskUser = "Pelanggan";
    public const string ServiceName = "WarnetAgent";
    public const int ServerPort = 5000;
    public const string MarkerText = "warnet-customer-pc v1";

    public static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Warnet");
    public static string MarkerPath => Path.Combine(DataFolder, "customer-pc.marker");
    public static string JournalPath => Path.Combine(DataFolder, "agent-undo.json");

    // The cashier PC address typed in the setup: an IPv4 address on the LAN, e.g. 192.168.1.10. null = OK.
    public static string? ServerIpError(string? text)
    {
        var t = (text ?? "").Trim();
        var parts = t.Split('.');
        if (parts.Length != 4 || parts.Any(p => p.Length is 0 or > 3 || !p.All(char.IsAsciiDigit) || int.Parse(p) > 255 || (p.Length > 1 && p[0] == '0')))
            return "Tulis alamat IP komputer kasir, contoh 192.168.1.10.";
        var ip = IPAddress.Parse(t);
        var b = ip.GetAddressBytes();
        if (b[0] is 0 or 127 or >= 224 || t == "255.255.255.255") return "Alamat ini tidak bisa dipakai. Lihat alamat di halaman terakhir setup kasir.";
        return null;
    }

    public static string ServerUrl(string ip) => $"http://{ip.Trim()}:{ServerPort}";

    // Real restart / shutdown only on a PC that the setup really installed (marker written by the setup, service running
    // as a Windows service). Everything else (Sandbox dev runs, FakeAgent) keeps the simulation.
    public static bool IsInstalledCustomerPc(string? markerContent, bool runningAsService) =>
        runningAsService && markerContent is not null && markerContent.Trim().StartsWith(MarkerText, StringComparison.Ordinal);

    // The lock-down for the Pelanggan account (its own registry hive only), TRD 13.1.
    // DisableCMD = 2: the command prompt window is blocked, but .bat files (some game launchers) still run.
    public static IReadOnlyList<RegValue> PelangganPolicies { get; } =
    [
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableTaskMgr", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableRegistryTools", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableLockWorkstation", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableChangePassword", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoControlPanel", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRun", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoWinKeys", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoTrayContextMenu", 1),
        Dword(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoLogoff", 1),
        Dword(RegValue.Pelanggan, @"Software\Policies\Microsoft\Windows\System", "DisableCMD", 2),
    ];

    private const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

    // Machine-wide (no per-user version exists): auto-login for Pelanggan, and "Switch user" hidden.
    // The password is NOT here: it goes into the LSA secret "DefaultPassword" (like Sysinternals Autologon);
    // a plain-text DefaultPassword value is removed, AutoLogonCount too (it would stop auto-login after N times).
    public static IReadOnlyList<RegValue> MachineSettings(string computerName) =>
    [
        Sz(RegValue.Machine, Winlogon, "AutoAdminLogon", "1"),
        Sz(RegValue.Machine, Winlogon, "DefaultUserName", KioskUser),
        Sz(RegValue.Machine, Winlogon, "DefaultDomainName", computerName),
        RegValue.Absent(RegValue.Machine, Winlogon, "DefaultPassword"),
        RegValue.Absent(RegValue.Machine, Winlogon, "AutoLogonCount"),
        Dword(RegValue.Machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "HideFastUserSwitching", 1),
    ];

    private static RegValue Dword(string hive, string key, string name, int v) => new(hive, key, name, v.ToString(), RegValue.DwordKind);
    private static RegValue Sz(string hive, string key, string name, string v) => new(hive, key, name, v, RegValue.StringKind);
}

// One registry value. Value null = the value does not exist (before: it was missing; target: delete it).
public sealed record RegValue(string Hive, string Key, string Name, string? Value, string Kind)
{
    public const string Machine = "HKLM", Pelanggan = "PELANGGAN";
    public const string DwordKind = "dword", StringKind = "sz";
    public static RegValue Absent(string hive, string key, string name) => new(hive, key, name, null, StringKind);
    public bool Same(RegValue o) => Hive == o.Hive && string.Equals(Key, o.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(Name, o.Name, StringComparison.OrdinalIgnoreCase);
}

// Read / write registry values (the real registry in the setup, a dictionary in the tests).
public interface IRegistryStore
{
    RegValue Read(string hive, string key, string name);
    void Write(RegValue value);
    void Delete(string hive, string key, string name);
}

// Everything the setup changed, written down BEFORE each change (C:\ProgramData\Warnet\agent-undo.json, admins only).
// Uninstall (or a failed install) puts back exactly the old values. A second install (upgrade) keeps the first old values.
public sealed class UndoJournal
{
    public List<RegValue> Before { get; set; } = [];
    public bool UserCreated { get; set; }
    public bool LsaSecretExisted { get; set; }
    public string? LsaSecretOld { get; set; }      // DPAPI (machine), only when another auto-login password was there
    public bool LsaSaved { get; set; }
    public bool ServiceCreated { get; set; }
    public bool MarkerWritten { get; set; }

    // Remember the old value (once), then write the new one (or delete it when the target is Absent).
    public void Apply(IRegistryStore reg, IEnumerable<RegValue> targets, Action? saved = null)
    {
        foreach (var t in targets)
        {
            if (!Before.Any(b => b.Same(t)))
            {
                Before.Add(reg.Read(t.Hive, t.Key, t.Name));
                saved?.Invoke();   // written to disk before the change
            }
            if (t.Value is null) reg.Delete(t.Hive, t.Key, t.Name);
            else reg.Write(t);
        }
    }

    // Old values back, last change first. hive: only that hive (null = all).
    public void Restore(IRegistryStore reg, string? hive = null)
    {
        foreach (var b in Enumerable.Reverse(Before).Where(b => hive is null || b.Hive == hive).ToList())
        {
            if (b.Value is null) reg.Delete(b.Hive, b.Key, b.Name);
            else reg.Write(b);
        }
        Before.RemoveAll(b => hive is null || b.Hive == hive);
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
    public static UndoJournal FromJson(string json) => JsonSerializer.Deserialize<UndoJournal>(json) ?? new UndoJournal();
}
