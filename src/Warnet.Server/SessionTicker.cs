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
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, OpenPayments openPayments, WriteLock writeLock,
    OrderService? orders = null, QueueService? queue = null, ConnectionService? connection = null, SettingsService? settings = null)
    : BackgroundService
{
    public event Action? Ticked;           // screens redraw after each tick
    public event Action<int, int>? Warned; // pcId, minutes left (10 / 5 / 1)

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await ContinueAfterPauseAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                if (orders is not null) await orders.ExpireDueAsync();
                await TickOnceAsync();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"SessionTicker: {ex}"); }
            Ticked?.Invoke();
        }
    }

    public async Task TickOnceAsync()
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        // Grace waits while a payment for the PC is open (operator dialog, cash order, QRIS on the PC).
        var waiting = await AgentService.PcsWaitingForPaymentAsync(db, now);

        var warnings = new List<(int PcId, int Minutes)>();
        if (settings is not null) await settings.LoadRulesAsync(db);   // Alur 11: warnings and grace from Pengaturan → Aturan
        var warnAt = settings?.Warnings;
        var grace = settings?.GraceSeconds ?? PcSession.GraceSeconds;

        var running = await db.Sessions.Where(s => s.State != SessionState.Ended).ToListAsync();
        var pcIds = running.Select(s => s.PcId).ToList();
        var pcs = running.Count == 0 ? [] : await db.Pcs.AsNoTracking().Where(p => pcIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);   // one query, not one per PC
        // Alur 10: disconnected PCs stop their clock (before charging this second), reconnect, or end at the limit.
        if (connection is not null) await connection.TickAsync(db, now, running, pcs);
        foreach (var s in running)
        {
            var pc = pcs[s.PcId];
            var batches = await SaleService.BatchesOfAsync(db, s, pc.PcClassId);
            s.Tick(batches, now, openPayments.IsOpen(s.PcId) || waiting.Contains(s.PcId), grace);
            if (s.State == SessionState.Active && s.TakeWarning(s.SecondsLeft(batches, now), warnAt) is { } minutes)
                warnings.Add((s.PcId, minutes));
            if (s.State == SessionState.Ended)
                db.AuditLogs.Add(new AuditLog(now, null, AuditActions.SessionEnded, $"PC {pc.Number:00}, waktu habis"));
        }
        // After charging: batches whose validity is over lose their leftover minutes ("hangus"), not income.
        foreach (var b in await db.HourBatches.Where(b => b.MinutesBalance > 0 && b.ExpiresAtUtc <= now).ToListAsync())
        {
            var lost = b.ExpireIfDue(now);
            if (lost == 0) continue; // already charged to 0 in this tick
            var owner = b.MemberId is { } m ? $"member {m}" : b.TicketId is { } tk ? $"tiket {tk}" : $"sesi {b.SessionId}";
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.BatchExpired, $"{owner}: {b.PackageName}, {lost} menit hangus"));
        }
        await db.SaveChangesAsync();
        foreach (var (pcId, minutes) in warnings) Warned?.Invoke(pcId, minutes);
        // Alur 9: free PCs are held for the queue (same lock: a login can never slip in between).
        if (queue is not null) await queue.TickAsync(db, now, running.Where(s => s.IsRunning).Select(s => s.PcId).ToList(), waiting);
    }

    // The app was closed or crashed (all PCs locked): do not charge that time. No session ends because of it.
    public async Task ContinueAfterPauseAsync()
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var running = await db.Sessions.Where(s => s.State != SessionState.Ended).ToListAsync();
        foreach (var s in running) s.ContinueAfterPause(now);
        if (connection is not null) await connection.AppStartingAsync(db, running, now);   // Alur 10: PCs must connect again first
        await db.SaveChangesAsync();
    }
}
