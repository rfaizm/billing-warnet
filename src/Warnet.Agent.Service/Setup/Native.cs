using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace Warnet.Agent.Service.Setup;

// Windows API for the customer-PC setup (local users, profile, registry hive, LSA secret). Administrator only.
internal static class Native
{
    // ---------- local users ----------

    public static bool UserExists(string name) => NetUserGetInfo(null, name, 1, out var buf) is var r && Free(buf, r == 0);

    public static void CreateUser(string name, string password, string comment)
    {
        var info = new USER_INFO_1
        {
            usri1_name = name, usri1_password = password, usri1_priv = 1 /* USER_PRIV_USER */, usri1_comment = comment,
            usri1_flags = 0x0001 /* SCRIPT */ | 0x10000 /* DONT_EXPIRE_PASSWD */ | 0x0040 /* PASSWD_CANT_CHANGE */,
        };
        Check(NetUserAdd(null, 1, ref info, out _), "membuat akun Pelanggan");
    }

    public static void SetPassword(string name, string password)
    {
        var info = new USER_INFO_1003 { usri1003_password = password };
        Check(NetUserSetInfo(null, name, 1003, ref info, out _), "mengganti password akun Pelanggan");
    }

    // The local "Users" group (name differs per Windows language: found by its SID S-1-5-32-545).
    public static void AddToUsersGroup(string name)
    {
        var group = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null).Translate(typeof(NTAccount)).Value.Split('\\').Last();
        var member = new LOCALGROUP_MEMBERS_INFO_3 { lgrmi3_domainandname = $"{Environment.MachineName}\\{name}" };
        var r = NetLocalGroupAddMembers(null, group, 3, ref member, 1);
        if (r is not (0 or 1378 /* already a member */)) Check(r, "memasukkan Pelanggan ke grup Users");
    }

    public static void DeleteUserAndProfile(string name)
    {
        var sid = SidOf(name);
        DeleteProfile(sid, null, null);   // ignore errors: the profile may not exist
        Check(NetUserDel(null, name), "menghapus akun Pelanggan");
    }

    public static string SidOf(string name) =>
        ((SecurityIdentifier)new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier))).Value;

    // Enabled local accounts in the Administrators group (S-1-5-32-544).
    public static List<string> EnabledLocalAdmins()
    {
        var group = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Translate(typeof(NTAccount)).Value.Split('\\').Last();
        var result = new List<string>();
        var resume = IntPtr.Zero;
        Check(NetLocalGroupGetMembers(null, group, 2, out var buf, -1, out var read, out _, ref resume), "membaca grup Administrators");
        try
        {
            var size = Marshal.SizeOf<LOCALGROUP_MEMBERS_INFO_2>();
            for (var i = 0; i < read; i++)
            {
                var m = Marshal.PtrToStructure<LOCALGROUP_MEMBERS_INFO_2>(buf + i * size);
                var full = m.lgrmi2_domainandname ?? "";
                if (m.lgrmi2_sidusage != 1 /* SidTypeUser */ || !full.StartsWith(Environment.MachineName + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                var user = full[(Environment.MachineName.Length + 1)..];
                if (NetUserGetInfo(null, user, 1, out var ub) == 0)
                {
                    var flags = Marshal.PtrToStructure<USER_INFO_1>(ub).usri1_flags;
                    NetApiBufferFree(ub);
                    if ((flags & 0x0002 /* ACCOUNTDISABLE */) == 0) result.Add(user);
                }
            }
        }
        finally { NetApiBufferFree(buf); }
        return result;
    }

    // A login with an empty password works, or Windows answers "blank password not allowed here": no password.
    public static bool HasBlankPassword(string user)
    {
        if (LogonUser(user, ".", "", 2 /* INTERACTIVE */, 0, out var token)) { CloseHandle(token); return true; }
        return Marshal.GetLastWin32Error() == 1327;   // ERROR_ACCOUNT_RESTRICTION
    }

    // ---------- profile + registry hive ----------

    public static string EnsureProfile(string name, string sid)
    {
        var path = new StringBuilder(260);
        var hr = CreateProfile(sid, name, path, (uint)path.Capacity);
        if (hr == 0) return path.ToString();
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{sid}");
        return key?.GetValue("ProfileImagePath") as string is { } existing
            ? Environment.ExpandEnvironmentVariables(existing)
            : throw new InvalidOperationException($"Profil akun Pelanggan tidak bisa dibuat (0x{hr:X8}).");
    }

    public static void LoadHive(string mount, string file)
    {
        EnablePrivilege("SeBackupPrivilege");
        EnablePrivilege("SeRestorePrivilege");
        Check(RegLoadKey(new IntPtr(unchecked((int)0x80000003)) /* HKEY_USERS */, mount, file), "membuka registry akun Pelanggan");
    }

    public static void UnloadHive(string mount)
    {
        for (var i = 0; i < 10; i++)
        {
            if (RegUnLoadKey(new IntPtr(unchecked((int)0x80000003)), mount) == 0) return;
            Thread.Sleep(300);
        }
    }

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out var token)) throw new Win32Exception();
        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid)) throw new Win32Exception();
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x2 /* ENABLED */ };
            if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastWin32Error() == 1300 /* NOT_ALL_ASSIGNED */)
                throw new InvalidOperationException($"Hak {name} tidak bisa diaktifkan (jalankan sebagai administrator).");
        }
        finally { CloseHandle(token); }
    }

    // ---------- LSA secret (where Winlogon reads the auto-login password, like Sysinternals Autologon) ----------

    public static string? LsaRead(string key)
    {
        var policy = OpenPolicy();
        try
        {
            var name = new LSA_UNICODE_STRING(key);
            var status = LsaRetrievePrivateData(policy, ref name, out var data);
            name.Free();
            if (status != 0) return null;   // not there
            try
            {
                var s = Marshal.PtrToStructure<LSA_UNICODE_STRING>(data);
                return s.Length == 0 ? "" : Marshal.PtrToStringUni(s.Buffer, s.Length / 2);
            }
            finally { LsaFreeMemory(data); }
        }
        finally { LsaClose(policy); }
    }

    // value null = delete the secret.
    public static void LsaWrite(string key, string? value)
    {
        var policy = OpenPolicy();
        var name = new LSA_UNICODE_STRING(key);
        try
        {
            uint status;
            if (value is null) status = LsaStorePrivateData(policy, ref name, IntPtr.Zero);
            else
            {
                var data = new LSA_UNICODE_STRING(value);
                var p = Marshal.AllocHGlobal(Marshal.SizeOf<LSA_UNICODE_STRING>());
                try
                {
                    Marshal.StructureToPtr(data, p, false);
                    status = LsaStorePrivateData(policy, ref name, p);
                }
                finally { Marshal.FreeHGlobal(p); data.Free(); }
            }
            if (status != 0 && !(value is null && status == 0xC0000034 /* not found */))
                throw new Win32Exception((int)LsaNtStatusToWinError(status), "LSA secret");
        }
        finally { name.Free(); LsaClose(policy); }
    }

    private static IntPtr OpenPolicy()
    {
        var attr = new LSA_OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<LSA_OBJECT_ATTRIBUTES>() };
        var none = default(LSA_UNICODE_STRING);
        var status = LsaOpenPolicy(ref none, ref attr, 0x00000020 /* CREATE_SECRET */ | 0x00000004 /* GET_PRIVATE_INFORMATION */, out var policy);
        if (status != 0) throw new Win32Exception((int)LsaNtStatusToWinError(status), "LSA");
        return policy;
    }

    // ---------- helpers ----------

    private static bool Free(IntPtr buf, bool result) { if (buf != IntPtr.Zero) NetApiBufferFree(buf); return result; }

    private static void Check(int code, string what)
    {
        if (code != 0) throw new InvalidOperationException($"Gagal {what} (kode {code}: {new Win32Exception(code).Message}).");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct USER_INFO_1
    {
        public string usri1_name; public string usri1_password; public int usri1_password_age; public int usri1_priv;
        public string? usri1_home_dir; public string? usri1_comment; public int usri1_flags; public string? usri1_script_path;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct USER_INFO_1003 { public string usri1003_password; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct LOCALGROUP_MEMBERS_INFO_3 { public string lgrmi3_domainandname; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct LOCALGROUP_MEMBERS_INFO_2 { public IntPtr lgrmi2_sid; public int lgrmi2_sidusage; public string? lgrmi2_domainandname; }
    // Pack 4: the LUID comes right after the count, like in Windows.
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct TOKEN_PRIVILEGES { public int PrivilegeCount; public long Luid; public int Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory, ObjectName; public int Attributes; public IntPtr SecurityDescriptor, SecurityQualityOfService; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LSA_UNICODE_STRING
    {
        public ushort Length, MaximumLength;
        public IntPtr Buffer;
        public LSA_UNICODE_STRING(string s)
        {
            Buffer = Marshal.StringToHGlobalUni(s);
            Length = (ushort)(s.Length * 2);
            MaximumLength = (ushort)(Length + 2);
        }
        public void Free() { if (Buffer != IntPtr.Zero) { Marshal.ZeroFreeGlobalAllocUnicode(Buffer); Buffer = IntPtr.Zero; } }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserAdd(string? server, int level, ref USER_INFO_1 buf, out int err);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserSetInfo(string? server, string user, int level, ref USER_INFO_1003 buf, out int err);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr buf);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetUserDel(string? server, string user);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetLocalGroupAddMembers(string? server, string group, int level, ref LOCALGROUP_MEMBERS_INFO_3 buf, int count);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetLocalGroupGetMembers(string? server, string group, int level, out IntPtr buf, int max, out int read, out int total, ref IntPtr resume);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(IntPtr buf);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] private static extern int CreateProfile(string sid, string user, StringBuilder path, uint size);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] private static extern bool DeleteProfile(string sid, string? path, string? computer);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegLoadKey(IntPtr hKey, string subKey, string file);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegUnLoadKey(IntPtr hKey, string subKey);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, int len, IntPtr prev, IntPtr retLen);
    [DllImport("advapi32.dll")] private static extern uint LsaOpenPolicy(ref LSA_UNICODE_STRING system, ref LSA_OBJECT_ATTRIBUTES attr, int access, out IntPtr policy);
    [DllImport("advapi32.dll")] private static extern uint LsaStorePrivateData(IntPtr policy, ref LSA_UNICODE_STRING key, IntPtr data);
    [DllImport("advapi32.dll")] private static extern uint LsaRetrievePrivateData(IntPtr policy, ref LSA_UNICODE_STRING key, out IntPtr data);
    [DllImport("advapi32.dll")] private static extern uint LsaClose(IntPtr policy);
    [DllImport("advapi32.dll")] private static extern uint LsaFreeMemory(IntPtr buf);
    [DllImport("advapi32.dll")] private static extern uint LsaNtStatusToWinError(uint status);
}
