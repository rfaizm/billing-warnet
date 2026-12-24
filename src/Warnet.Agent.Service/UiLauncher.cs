using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Warnet.Agent.Service;

// A Windows Service runs in "session 0" and cannot show windows.
// So it starts the lock screen inside the logged-in user's session, and starts it again if it is closed.
public sealed class UiLauncher(IConfiguration config) : BackgroundService
{
    private Process? _ui;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var exe = config["ui"];
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            FileLog.Write($"Layar kunci tidak dijalankan: file '{exe}' tidak ada.");
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            if (_ui is null || _ui.HasExited)
            {
                try
                {
                    _ui = SessionProcess.StartInUserSession(exe, $"--kiosk --pc {config["pc"]} --server {config["server"] ?? "http://localhost:5000"}");
                    FileLog.Write($"Layar kunci dijalankan (PID {_ui.Id}).");
                }
                catch (Exception ex) { FileLog.Write($"Gagal menjalankan layar kunci: {ex.Message}"); }
            }
            try { await Task.Delay(3000, ct); } catch (OperationCanceledException) { break; }
        }

        // Service stops -> close the lock screen too.
        try { _ui?.Kill(); } catch { /* already closed */ }
    }
}

// Windows API to start a program in the active user session from a service (needs SYSTEM).
internal static class SessionProcess
{
    public static Process StartInUserSession(string exe, string args)
    {
        var session = ActiveSessionId() ?? throw new InvalidOperationException("Belum ada user yang login.");
        if (!WTSQueryUserToken(session, out var userToken)) throw new InvalidOperationException($"WTSQueryUserToken gagal ({Marshal.GetLastWin32Error()}).");
        try
        {
            if (!DuplicateTokenEx(userToken, 0x02000000 /* MAXIMUM_ALLOWED */, IntPtr.Zero, 2 /* impersonation */, 1 /* primary */, out var token))
                throw new InvalidOperationException("DuplicateTokenEx gagal.");
            try
            {
                CreateEnvironmentBlock(out var env, token, false);
                var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>(), lpDesktop = @"winsta0\default" };
                var cmd = $"\"{exe}\" {args}";
                if (!CreateProcessAsUser(token, null, cmd, IntPtr.Zero, IntPtr.Zero, false,
                        0x00000400 /* CREATE_UNICODE_ENVIRONMENT */, env, Path.GetDirectoryName(exe), ref si, out var pi))
                    throw new InvalidOperationException($"CreateProcessAsUser gagal ({Marshal.GetLastWin32Error()}).");
                DestroyEnvironmentBlock(env);
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return Process.GetProcessById(pi.dwProcessId);
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(userToken); }
    }

    // The session that is "Active" (console or remote, e.g. Windows Sandbox).
    private static uint? ActiveSessionId()
    {
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var list, out var count)) return null;
        try
        {
            var size = Marshal.SizeOf<SessionInfo>();
            for (var i = 0; i < count; i++)
            {
                var s = Marshal.PtrToStructure<SessionInfo>(list + i * size);
                if (s.State == 0 /* WTSActive */ && s.SessionId != 0) return s.SessionId;
            }
            return null;
        }
        finally { WTSFreeMemory(list); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SessionInfo { public uint SessionId; public IntPtr WinStationName; public int State; }

    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr newToken);
    [DllImport("userenv.dll", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv.dll")] private static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(IntPtr token, string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string? dir, ref StartupInfo si, out ProcessInformation pi);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

// Simple log file (the folder is given with --log). Never logs PINs, passwords or keys.
public static class FileLog
{
    public static string? Folder { get; set; }

    public static void Write(string line)
    {
        if (string.IsNullOrWhiteSpace(Folder)) return;
        try
        {
            Directory.CreateDirectory(Folder);
            lock (typeof(FileLog))
                File.AppendAllText(Path.Combine(Folder, "agent-service.log"), $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch { /* logging must never stop the service */ }
    }
}
