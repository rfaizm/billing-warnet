using System.Diagnostics;

namespace Warnet.Agent.Service;

// Customer PC rule: Task Manager may not be used (it can end the lock screen or a session).
// The Windows policy "DisableTaskMgr" is not always enough (e.g. an admin user, Windows Sandbox),
// so the service (SYSTEM) also closes Task Manager within a second, every time it appears.
// This service only runs on customer PCs / inside Windows Sandbox, never on the dev laptop.
public sealed class TaskManagerBlocker : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            foreach (var p in Process.GetProcessesByName("Taskmgr"))
            {
                try
                {
                    p.Kill();
                    FileLog.Write($"Task Manager ditutup (PID {p.Id}).");
                }
                catch (Exception ex) { FileLog.Write($"Task Manager tidak bisa ditutup: {ex.Message}"); }
                finally { p.Dispose(); }
            }
        }
    }
}
