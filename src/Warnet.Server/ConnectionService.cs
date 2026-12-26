using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// How a disconnected session looks on the dashboard.
public sealed record DisconnectInfo(long SecondsAway, int WindowSeconds, bool EndsAtLimit, bool NeedsDecision);

// The previous run of the app: how long it was off, and how it ended ("closed", "crash", or "" = it just stopped:
// power cut / killed). Shown once after login.
public sealed record PreviousRun(DateTime LastAliveUtc, DateTime StartedUtc, string How, int SessionsAtStart)
{
    public TimeSpan Downtime => StartedUtc - LastAliveUtc;
}

// Alur 10: PCs that lose the connection to the server (LAN cable, switch, PC hangs) and the app being off.
// The rules run every second inside the session ticker (same write lock as logins and sales).
public sealed class ConnectionService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, HeartbeatMonitor heartbeats, PcLive live)
{
    public const string HowClosed = "closed", HowCrash = "crash";
    private static readonly TimeSpan AliveEvery = TimeSpan.FromSeconds(10);

    private int? _window;
    private DateTime _lastAlive = DateTime.MinValue;

    public DateTime? AppStartedUtc { get; private set; }
    public PreviousRun? Previous { get; private set; }

    // ================= the reconnect window ("Koneksi putus" in Pengaturan) =================

    public int WindowSeconds => _window ?? DefaultWindow;

    // DEV ONLY (Debug build): WARNET_RECONNECT_WINDOW_SECONDS=30 to test without waiting 10 minutes.
    private static int DefaultWindow =>
#if DEBUG
        int.TryParse(Environment.GetEnvironmentVariable("WARNET_RECONNECT_WINDOW_SECONDS"), out var dev) && dev > 0 ? dev :
#endif
        ConnectionRules.DefaultWindowSeconds;

    public async Task<int> WindowSecondsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await WindowAsync(db);
    }

    private async Task<int> WindowAsync(WarnetDbContext db)
    {
        if (_window is { } w) return w;
#if DEBUG
        if (Environment.GetEnvironmentVariable("WARNET_RECONNECT_WINDOW_SECONDS") is { Length: > 0 }) return (_window = DefaultWindow).Value;
#endif
        var raw = await db.Settings.Where(s => s.Key == Setting.ReconnectWindowSeconds).Select(s => s.Value).FirstOrDefaultAsync();
        _window = int.TryParse(raw, out var v) && ConnectionRules.WindowAllowed(v) ? v : ConnectionRules.DefaultWindowSeconds;
        return _window.Value;
    }

    public async Task SetWindowSecondsAsync(OperatorSession op, int seconds)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        if (!ConnectionRules.WindowAllowed(seconds)) throw new InvalidOperationException("Pilih 5, 10, 15, atau 30 menit.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var old = await WindowAsync(db);
        var row = await db.Settings.SingleOrDefaultAsync(s => s.Key == Setting.ReconnectWindowSeconds);
        if (row is null) db.Settings.Add(new Setting(Setting.ReconnectWindowSeconds, seconds.ToString()));
        else row.Set(seconds.ToString());
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.SettingChanged, $"Batas koneksi putus: {old / 60} menit -> {seconds / 60} menit"));
        await db.SaveChangesAsync();
        _window = seconds;
    }

    public DisconnectInfo? Info(PcSession s, DateTime nowUtc)
    {
        if (s.DisconnectedAtUtc is not { } since || !s.IsRunning) return null;
        // Right after the app starts every PC still has to connect again: not "Terputus" yet.
        if (AppStartedUtc is { } started && since <= started && nowUtc - started < ConnectionRules.StartupGrace) return null;
        return new DisconnectInfo((long)(nowUtc - since).TotalSeconds, WindowSeconds, ConnectionRules.EndsAtLimit(s),
            ConnectionRules.NeedsDecision(s, nowUtc, WindowSeconds));
    }

    // ================= app start / alive / exit =================

    // At app start (before the first tick): no PC is connected yet. Every running session stops its clock and gets a
    // fresh reconnect window from now, however long the app was off. Nothing ends because the app was closed.
    public async Task AppStartingAsync(WarnetDbContext db, IReadOnlyList<PcSession> running, DateTime nowUtc)
    {
        AppStartedUtc = nowUtc;
        foreach (var s in running) s.DisconnectAtAppStart(nowUtc);

        var settings = await db.Settings.Where(s => s.Key == Setting.AppLastAliveUtc || s.Key == Setting.AppLastExit).ToDictionaryAsync(s => s.Key);
        if (settings.TryGetValue(Setting.AppLastAliveUtc, out var alive)
            && DateTime.TryParse(alive.Value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var lastAlive))
        {
            var how = settings.TryGetValue(Setting.AppLastExit, out var exit) ? exit.Value : "";
            Previous = new PreviousRun(DateTime.SpecifyKind(lastAlive, DateTimeKind.Utc), nowUtc, how, running.Count(s => !s.IsWaiting));
            db.AuditLogs.Add(new AuditLog(nowUtc, null, AuditActions.AppStarted,
                $"aplikasi mati {Fmt.Clock((long)Previous.Downtime.TotalSeconds)} ({(how == HowClosed ? "ditutup" : how == HowCrash ? "crash" : "mati mendadak")}), {Previous.SessionsAtStart} sesi berjalan"));
        }
        SetSetting(db, Setting.AppLastExit, "");
        SetSetting(db, Setting.AppLastAliveUtc, nowUtc.ToString("O"));
        _lastAlive = nowUtc;
    }

    // "closed" (password checked) or "crash" (written by the crash handler).
    public async Task MarkExitAsync(string how)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        SetSetting(db, Setting.AppLastExit, how);
        SetSetting(db, Setting.AppLastAliveUtc, Now.ToString("O"));
        await db.SaveChangesAsync();
    }

    private static void SetSetting(WarnetDbContext db, string key, string value)
    {
        var row = db.Settings.Local.FirstOrDefault(s => s.Key == key) ?? db.Settings.FirstOrDefault(s => s.Key == key);
        if (row is null) db.Settings.Add(new Setting(key, value));
        else row.Set(value);
    }

    // ================= every second (inside the ticker's lock, before the clocks run) =================

    public async Task TickAsync(WarnetDbContext db, DateTime now, IReadOnlyList<PcSession> running, IReadOnlyDictionary<int, Pc> pcs)
    {
        AppStartedUtc ??= now;
        var window = await WindowAsync(db);

        foreach (var s in running.Where(s => s.IsRunning && !s.IsWaiting))
        {
            if (live.IsRestarting(s.PcId)) continue;                 // Alur 6: "Restart" has its own pause
            var pc = pcs[s.PcId];
            var online = heartbeats.IsOnline(s.PcId) && !live.IsOff(s.PcId);

            if (!online && !s.Disconnected)
            {
                // Lost at its last heartbeat (not now, 15 s later): that gap is not charged.
                var last = heartbeats.LastBeat(s.PcId)?.UtcDateTime ?? now;
                var since = AppStartedUtc is { } started && last < started ? started : last;
                s.Disconnect(since, now, await SaleService.BatchesOfAsync(db, s, pc.PcClassId));
                Audit(db, now, $"PC {pc.Number:00}: koneksi terputus, waktu berhenti");
            }
            else if (online && s.Disconnected)
            {
                s.Reconnect();
                live.SetNotice(s.PcId, ConnectionRules.ReconnectedText, TimeSpan.FromSeconds(20));
                Audit(db, now, $"PC {pc.Number:00}: tersambung lagi, sesi lanjut");
            }
            else if (s.Disconnected && ConnectionRules.EndsAtLimit(s) && ConnectionRules.WindowPassed(s, now, window))
            {
                // Member / ticket: the session ends, the time left stays in the account / on the ticket.
                await EndAsync(db, s, now);
                (await db.Pcs.SingleAsync(p => p.Id == s.PcId)).SetLockNotice(ConnectionRules.LostTooLongText(s.TicketId is not null));
                Audit(db, now, $"PC {pc.Number:00}: koneksi terputus lebih dari {window / 60} menit, sesi selesai, sisa waktu disimpan");
            }
            // A guest without ticket: "Perlu keputusan" (DashboardService shows it). Nothing ends by itself.
        }

        // A session started on a PC with a "connection lost too long" note: the note is old now.
        var noted = pcs.Values.Where(p => p.LockNotice is not null && running.Any(s => s.IsRunning && s.PcId == p.Id)).Select(p => p.Id).ToList();
        if (noted.Count > 0)
            await db.Pcs.Where(p => noted.Contains(p.Id)).ExecuteUpdateAsync(x => x.SetProperty(p => p.LockNotice, (string?)null));

        // The app is alive: written every 10 s, so after a crash / power cut we know how long it was off.
        if (now - _lastAlive >= AliveEvery)
        {
            SetSetting(db, Setting.AppLastAliveUtc, now.ToString("O"));
            _lastAlive = now;
        }
    }

    // Ends a session of a disconnected PC: cash orders of that PC are cancelled (no money taken yet). An open QRIS
    // is NOT cancelled here: it may already be paid. The payment check settles it (hours go to the ticket / member).
    internal static async Task EndAsync(WarnetDbContext db, PcSession s, DateTime now)
    {
        var pc = await db.Pcs.AsNoTracking().SingleAsync(p => p.Id == s.PcId);
        foreach (var o in await db.PendingOrders.Where(o => o.PcId == s.PcId && o.Status == OrderStatus.Pending).ToListAsync())
        {
            o.Cancel();
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.OrderCancelled, $"pesanan {o.Code} (PC {pc.Number:00} terputus)"));
        }
        s.End(await SaleService.BatchesOfAsync(db, s, pc.PcClassId), now);
    }

    private static void Audit(WarnetDbContext db, DateTime now, string detail) =>
        db.AuditLogs.Add(new AuditLog(now, null, AuditActions.Connection, detail));

    private DateTime Now => time.GetUtcNow().UtcDateTime;
}
