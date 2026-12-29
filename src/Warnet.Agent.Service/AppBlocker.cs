using System.Diagnostics;

namespace Warnet.Agent.Service;

// Closes apps that may not run on a customer PC, every second:
// - Task Manager, always (it can end the lock screen or a session; the policy "DisableTaskMgr" is not always enough)
// - Alur 6: apps the operator blocked ("Blokir" = all PCs), e.g. steam.exe
// This service only runs on customer PCs / inside Windows Sandbox, never on the dev laptop.
public sealed class AppBlocker(IConfiguration config) : BackgroundService
{
    // Windows and our own programs are never closed, whatever the list says.
    private static readonly HashSet<string> Never =
        ["explorer", "svchost", "csrss", "winlogon", "dwm", "lsass", "services", "smss", "wininit", "system", "idle", "fontdrvhost", "sihost"];

    private volatile string[] _blocked = [];

    public void SetBlocked(IEnumerable<string> exeNames)
    {
        _blocked = exeNames.Select(n => Path.GetFileNameWithoutExtension(n.Trim()).ToLowerInvariant())
            .Where(n => n.Length > 0 && !Never.Contains(n) && !n.StartsWith("warnet.")).Distinct().ToArray();
        FileLog.Write($"Daftar blokir: {(_blocked.Length == 0 ? "(kosong)" : string.Join(", ", _blocked))}");
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            // Alur 11: on an installed PC only the Pelanggan session (the owner's admin session is left alone).
            var kioskUser = config["kiosk-user"];
            uint? only = null;
            if (!string.IsNullOrEmpty(kioskUser))
            {
                if (SessionProcess.ActiveSession() is not { } s || !string.Equals(s.User, kioskUser, StringComparison.OrdinalIgnoreCase)) continue;
                only = s.Id;
            }
            foreach (var name in _blocked.Prepend("taskmgr"))
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (only is { } sid && p.SessionId != sid) continue;
                        p.Kill();
                        FileLog.Write($"{p.ProcessName}.exe ditutup (PID {p.Id}){(name == "taskmgr" ? "" : ", diblokir operator")}.");
                    }
                    catch (Exception ex) { FileLog.Write($"{name}.exe tidak bisa ditutup: {ex.Message}"); }
                    finally { p.Dispose(); }
                }
        }
    }
}
