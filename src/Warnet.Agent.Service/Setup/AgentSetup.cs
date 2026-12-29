using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Warnet.Contracts;

namespace Warnet.Agent.Service.Setup;

// Alur 11 part 2: what WarnetAgentSetup.exe runs (as administrator) after copying the files:
//   Warnet.Agent.Service.exe setup check-admins
//   Warnet.Agent.Service.exe setup apply --server 192.168.1.10
//   Warnet.Agent.Service.exe setup undo [--delete-user]
// ONLY on a customer PC / inside Windows Sandbox. The setup asks the person first; this code never runs by itself.
// Exit codes: 0 OK, 2 OK with a warning, 3 refused (nothing changed), 1 failed (changes rolled back).
public static class AgentSetup
{
    public static int Run(string[] args)
    {
        try
        {
            return args switch
            {
                ["check-admins", ..] => CheckAdmins(),
                ["apply", "--server", var ip, ..] => Apply(ip, args.Contains("--no-start")),
                ["undo", ..] => Undo(args.Contains("--delete-user")),
                _ => Usage()
            };
        }
        catch (Exception ex)
        {
            Say($"GAGAL: {ex.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Say("Pakai: setup check-admins | setup apply --server <ip> | setup undo [--delete-user]");
        return 3;
    }

    private static void Say(string line)
    {
        Console.WriteLine(line);
        FileLog.Write("setup: " + line);   // never passwords
    }

    // ================= safety: never lock the owner out =================

    // An enabled local admin account other than Pelanggan must exist. Warn when it seems to have no password.
    private static int CheckAdmins()
    {
        var admins = Native.EnabledLocalAdmins().Where(a => !a.Equals(AgentInstallRules.KioskUser, StringComparison.OrdinalIgnoreCase)).ToList();
        if (admins.Count == 0)
        {
            Say("TIDAK ADA akun administrator lain yang aktif di PC ini. Buat dulu satu akun admin dengan password, lalu ulangi setup.");
            return 3;
        }
        var blank = admins.Where(Native.HasBlankPassword).ToList();
        Say($"Akun admin untuk perawatan: {string.Join(", ", admins)}");
        if (blank.Count > 0)
        {
            Say($"PERINGATAN: akun {string.Join(", ", blank)} sepertinya TANPA password. Beri password dulu supaya pelanggan tidak bisa masuk ke akun admin.");
            return 2;
        }
        return 0;
    }

    // ================= install =================

    private static int Apply(string ip, bool noStart)
    {
        if (AgentInstallRules.ServerIpError(ip) is { } ipError) { Say(ipError); return 3; }
        if (CheckAdmins() == 3) return 3;
        Directory.CreateDirectory(AgentInstallRules.DataFolder);
        var journal = LoadJournal();
        try
        {
            // 1. The Pelanggan account (standard user, random password nobody sees).
            var password = NewPassword();
            if (Native.UserExists(AgentInstallRules.KioskUser)) Native.SetPassword(AgentInstallRules.KioskUser, password);
            else
            {
                Native.CreateUser(AgentInstallRules.KioskUser, password, "Akun pelanggan warnet (dibuat oleh WarnetAgentSetup)");
                journal.UserCreated = true;
                SaveJournal(journal);
            }
            Native.AddToUsersGroup(AgentInstallRules.KioskUser);
            Say("Akun Pelanggan siap.");

            // 2. Lock-down in the Pelanggan registry only.
            using (var hive = PelangganHive.Open())
            {
                var reg = new WinRegistry(hive.Root);
                journal.Apply(reg, AgentInstallRules.PelangganPolicies, () => SaveJournal(journal));
            }
            SaveJournal(journal);
            Say("Pembatasan untuk akun Pelanggan dipasang.");

            // 3. Auto-login: machine-wide values + the password as LSA secret (never as plain registry text).
            if (!journal.LsaSaved)
            {
                var old = Native.LsaRead("DefaultPassword");
                journal.LsaSecretExisted = old is not null;
                journal.LsaSecretOld = old is null ? null : Dpapi.Protect(old, machine: true);
                journal.LsaSaved = true;
                SaveJournal(journal);
            }
            journal.Apply(new WinRegistry(null), AgentInstallRules.MachineSettings(Environment.MachineName), () => SaveJournal(journal));
            Native.LsaWrite("DefaultPassword", password);
            SaveJournal(journal);
            Say("Login otomatis ke akun Pelanggan diatur.");

            // 4. The Windows service (Automatic, restarts after a failure), starting the lock screen for Pelanggan only.
            var exe = Environment.ProcessPath!;
            var ui = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(exe)!)!, "ui", "Warnet.Agent.UI.exe");
            var bin = $"\"{exe}\" --server {AgentInstallRules.ServerUrl(ip)} --ui \"{ui}\" --log \"{Path.Combine(AgentInstallRules.DataFolder, "logs")}\" --kiosk-user {AgentInstallRules.KioskUser}";
            if (Sc("query", AgentInstallRules.ServiceName) != 0)
            {
                Sc("create", AgentInstallRules.ServiceName, "binPath=", bin, "start=", "auto", "DisplayName=", "Warnet Agent");
                journal.ServiceCreated = true;
                SaveJournal(journal);
            }
            else Sc("config", AgentInstallRules.ServiceName, "binPath=", bin, "start=", "auto");
            Sc("description", AgentInstallRules.ServiceName, "Billing warnet C3NeT: layar kunci dan sambungan ke komputer kasir.");
            Sc("failure", AgentInstallRules.ServiceName, "reset=", "86400", "actions=", "restart/2000/restart/5000/restart/10000");
            Say($"Service {AgentInstallRules.ServiceName} dipasang (server {AgentInstallRules.ServerUrl(ip)}).");

            // 5. Marker: real restart / shutdown are allowed on this PC.
            File.WriteAllText(AgentInstallRules.MarkerPath, $"{AgentInstallRules.MarkerText}\n{DateTime.UtcNow:O}\n");
            RestrictToAdmins(AgentInstallRules.MarkerPath);
            journal.MarkerWritten = true;
            SaveJournal(journal);

            if (!noStart) Sc("start", AgentInstallRules.ServiceName);
            Say("SELESAI. Restart PC: Windows masuk otomatis ke akun Pelanggan dan layar pendaftaran PC muncul.");
            return 0;
        }
        catch (Exception ex)
        {
            Say($"GAGAL di tengah jalan: {ex.Message}. Semua perubahan dikembalikan.");
            try { UndoWith(journal, deleteUser: journal.UserCreated); } catch (Exception undoEx) { Say($"Pengembalian tidak lengkap: {undoEx.Message}"); }
            return 1;
        }
    }

    // ================= uninstall =================

    private static int Undo(bool deleteUser)
    {
        var journal = File.Exists(AgentInstallRules.JournalPath) ? LoadJournal() : new UndoJournal();
        UndoWith(journal, deleteUser);
        Say("Semua pengaturan PC pelanggan dikembalikan seperti sebelum setup.");
        return 0;
    }

    private static void UndoWith(UndoJournal journal, bool deleteUser)
    {
        // Service first (it holds the program files).
        if (Sc("query", AgentInstallRules.ServiceName) == 0)
        {
            Sc("stop", AgentInstallRules.ServiceName);
            for (var i = 0; i < 20 && Sc("query", AgentInstallRules.ServiceName, quietRunningCheck: true) == 0; i++) Thread.Sleep(500);
            foreach (var p in Process.GetProcessesByName("Warnet.Agent.UI")) { try { p.Kill(); } catch { } }
            Sc("delete", AgentInstallRules.ServiceName);   // uninstall removes the service (also when an older setup made it)
        }

        journal.Restore(new WinRegistry(null), RegValue.Machine);
        if (journal.LsaSaved)
        {
            Native.LsaWrite("DefaultPassword", journal.LsaSecretExisted ? Dpapi.Unprotect(journal.LsaSecretOld, machine: true) : null);
            journal.LsaSaved = false;
        }

        var removeUser = deleteUser && Native.UserExists(AgentInstallRules.KioskUser);
        if (journal.Before.Any(b => b.Hive == RegValue.Pelanggan) && !removeUser && Native.UserExists(AgentInstallRules.KioskUser))
        {
            using var hive = PelangganHive.Open();
            journal.Restore(new WinRegistry(hive.Root), RegValue.Pelanggan);
        }
        if (removeUser)
        {
            Native.DeleteUserAndProfile(AgentInstallRules.KioskUser);
            Say("Akun Pelanggan dan profilnya dihapus.");
        }

        if (File.Exists(AgentInstallRules.MarkerPath)) File.Delete(AgentInstallRules.MarkerPath);
        if (File.Exists(AgentInstallRules.JournalPath)) File.Delete(AgentInstallRules.JournalPath);
    }

    // ================= helpers =================

    private static UndoJournal LoadJournal() =>
        File.Exists(AgentInstallRules.JournalPath) ? UndoJournal.FromJson(File.ReadAllText(AgentInstallRules.JournalPath)) : new UndoJournal();

    private static void SaveJournal(UndoJournal j)
    {
        File.WriteAllText(AgentInstallRules.JournalPath, j.ToJson());
        RestrictToAdmins(AgentInstallRules.JournalPath);
    }

    // Administrators + SYSTEM only (the journal may hold an old auto-login password, DPAPI-protected).
    private static void RestrictToAdmins(string path)
    {
        var sec = new FileSecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(sec);
    }

    // 24 random characters from letters, digits and signs. Never printed or logged.
    private static string NewPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%*-_=+";
        return "Wn9!" + new string(Enumerable.Range(0, 24).Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
    }

    private static int Sc(string verb, string service, params string[] rest) => Sc(verb, service, false, rest);

    private static int Sc(string verb, string service, bool quietRunningCheck, params string[] rest)
    {
        var psi = new ProcessStartInfo("sc.exe") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        psi.ArgumentList.Add(verb);
        psi.ArgumentList.Add(service);
        foreach (var r in rest) psi.ArgumentList.Add(r);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (quietRunningCheck) return output.Contains("STOPPED") ? 1 : 0;   // 0 = still running / stopping
        return p.ExitCode;
    }
}

// The Pelanggan registry hive: already loaded (the user is logged in) or loaded from its NTUSER.DAT for the change.
internal sealed class PelangganHive : IDisposable
{
    private const string Mount = "WarnetPelanggan";
    private readonly bool _loadedByUs;
    public RegistryKey Root { get; }

    private PelangganHive(RegistryKey root, bool loadedByUs) { Root = root; _loadedByUs = loadedByUs; }

    public static PelangganHive Open()
    {
        var sid = Native.SidOf(AgentInstallRules.KioskUser);
        if (Registry.Users.OpenSubKey(sid, writable: true) is { } loaded) return new PelangganHive(loaded, false);
        var profile = Native.EnsureProfile(AgentInstallRules.KioskUser, sid);
        Native.LoadHive(Mount, Path.Combine(profile, "NTUSER.DAT"));
        return new PelangganHive(Registry.Users.OpenSubKey(Mount, writable: true) ?? throw new InvalidOperationException("Registry akun Pelanggan tidak bisa dibuka."), true);
    }

    public void Dispose()
    {
        Root.Dispose();
        if (_loadedByUs)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Native.UnloadHive(Mount);
        }
    }
}

// IRegistryStore on the real registry. HKLM, or the Pelanggan hive root given.
internal sealed class WinRegistry(RegistryKey? pelanggan) : IRegistryStore
{
    private RegistryKey Root(string hive) =>
        hive == RegValue.Machine ? Registry.LocalMachine : pelanggan ?? throw new InvalidOperationException("Registry Pelanggan tidak terbuka.");

    public RegValue Read(string hive, string key, string name)
    {
        using var k = Root(hive).OpenSubKey(key);
        var v = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v is null) return RegValue.Absent(hive, key, name);
        return k!.GetValueKind(name) == RegistryValueKind.DWord
            ? new RegValue(hive, key, name, Convert.ToInt32(v).ToString(), RegValue.DwordKind)
            : new RegValue(hive, key, name, v.ToString(), RegValue.StringKind);
    }

    public void Write(RegValue value)
    {
        using var k = Root(value.Hive).CreateSubKey(value.Key, writable: true);
        if (value.Kind == RegValue.DwordKind) k.SetValue(value.Name, int.Parse(value.Value!), RegistryValueKind.DWord);
        else k.SetValue(value.Name, value.Value!, RegistryValueKind.String);
    }

    public void Delete(string hive, string key, string name)
    {
        using var k = Root(hive).OpenSubKey(key, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }
}
