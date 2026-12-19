using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Only one writer at a time for sessions and hour batches (ticker and sales).
// ponytail: one global lock; fine for 24 PCs, use per-PC locks if it ever gets slow.
public sealed class WriteLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IDisposable> EnterAsync()
    {
        await _gate.WaitAsync();
        return new Release(_gate);
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}

// PCs that have a payment dialog open right now (grace countdown waits for them).
public sealed class OpenPayments
{
    private readonly HashSet<int> _pcIds = [];

    public IDisposable Open(int pcId)
    {
        lock (_pcIds) _pcIds.Add(pcId);
        return new Closer(() => { lock (_pcIds) _pcIds.Remove(pcId); });
    }

    public bool IsOpen(int pcId)
    {
        lock (_pcIds) return _pcIds.Contains(pcId);
    }

    private sealed class Closer(Action close) : IDisposable
    {
        public void Dispose() => close();
    }
}

// Runs every second inside the operator app: takes minutes, starts grace, ends sessions.
public sealed class SessionTicker(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, OpenPayments openPayments, WriteLock writeLock)
    : BackgroundService
{
    public event Action? Ticked;  // screens redraw after each tick

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await ContinueAfterPauseAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await TickOnceAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SessionTicker: {ex}"); }
            Ticked?.Invoke();
        }
    }

    public async Task TickOnceAsync()
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;

        foreach (var s in await db.Sessions.Where(s => s.State != SessionState.Ended).ToListAsync())
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == s.PcId);
            var batches = await SaleService.BatchesOfAsync(db, s, pc.PcClassId);
            s.Tick(batches, now, openPayments.IsOpen(s.PcId));
            if (s.State == SessionState.Ended)
                db.AuditLogs.Add(new AuditLog(now, null, AuditActions.SessionEnded, $"PC {pc.Number:00}, waktu habis"));
        }
        await db.SaveChangesAsync();
    }

    // The app was closed (all PCs locked): do not charge that time.
    private async Task ContinueAfterPauseAsync()
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var s in await db.Sessions.Where(s => s.State != SessionState.Ended).ToListAsync())
            s.ContinueAfterPause(now);
        await db.SaveChangesAsync();
    }
}
