using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// One person in the queue, as the screens see it (a copy, made once per second).
public sealed record QueueItem(
    int Id, string Name, string? Phone, int ClassId, QueueSource Source, QueueStatus Status, int? PcId, int? PcNumber,
    DateTime QueuedAtUtc, DateTime? HoldUntilUtc, bool Extended, DateTime? EndedAtUtc, long Order)
{
    public long SecondsLeft(DateTime nowUtc) =>
        HoldUntilUtc is { } until ? Math.Max(0, (long)Math.Ceiling((until - nowUtc).TotalSeconds)) : 0;

    public bool HoldsPc => Status is QueueStatus.Called or QueueStatus.Arrived;
}

public sealed record QueueClass(int ClassId, string Name, SeatClass Kind, IReadOnlyList<int> FreePcNumbers);

// TV screen data: names and PC numbers only, NEVER phone numbers.
public sealed record TvCalled(string Name, int PcNumber, long SecondsLeft);
public sealed record TvWaiting(int No, string Name);
public sealed record TvColumn(string ClassName, SeatClass Kind, int FreePcs, IReadOnlyList<TvCalled> Called, IReadOnlyList<TvWaiting> Waiting);

// Everything the queue screens show. Made by the server after each tick / action; screens never query per second.
public sealed record QueueSnapshot(
    DateTime AtUtc, int HoldSeconds, IReadOnlyList<QueueClass> Classes, IReadOnlyList<QueueItem> Items, IReadOnlySet<int> ReleasedPcIds)
{
    public static readonly QueueSnapshot Empty = new(DateTime.MinValue, QueueRules.DefaultHoldSeconds, [], [], new HashSet<int>());

    // Called first, then waiting, in line order. "#1 #2 #3".
    public IReadOnlyList<QueueItem> Line(int classId) => Items
        .Where(i => i.ClassId == classId && i.Status is QueueStatus.Waiting or QueueStatus.Called)
        .OrderBy(i => i.Status == QueueStatus.Called ? 0 : 1).ThenBy(i => i.Order).ToList();

    public IReadOnlyList<QueueItem> InClass(int classId, QueueStatus status) =>
        Items.Where(i => i.ClassId == classId && i.Status == status).OrderBy(i => i.EndedAtUtc ?? i.QueuedAtUtc).ToList();

    public IReadOnlyList<QueueItem> DoneToday(int take = 6) =>
        Items.Where(i => i.Status == QueueStatus.Done).OrderByDescending(i => i.EndedAtUtc).Take(take).ToList();

    public QueueItem? HoldOn(int pcId) => Items.FirstOrDefault(i => i.PcId == pcId && i.HoldsPc);

    public int OpenCount => Items.Count(i => i.Status is QueueStatus.Waiting or QueueStatus.Called);
    public int CalledCount => Items.Count(i => i.Status == QueueStatus.Called);
    public bool HasWaiting(int classId) => Items.Any(i => i.ClassId == classId && i.Status == QueueStatus.Waiting);
    public string ClassName(int classId) => Classes.FirstOrDefault(c => c.ClassId == classId)?.Name ?? "?";

    // TV: who is called, then up to max(1, 6 - 2 x called) waiting names, "+n orang lagi" for the rest.
    public IReadOnlyList<TvColumn> Tv() => Classes.Select(c =>
    {
        var line = Line(c.ClassId);
        var called = line.Where(i => i.Status == QueueStatus.Called)
            .Select(i => new TvCalled(i.Name.ToUpperInvariant(), i.PcNumber ?? 0, i.SecondsLeft(AtUtc))).ToList();
        var waiting = line.Select((i, n) => (i, n)).Where(x => x.i.Status == QueueStatus.Waiting)
            .Select(x => new TvWaiting(x.n + 1, x.i.Name.ToUpperInvariant())).ToList();
        return new TvColumn(c.Name, c.Kind, c.FreePcNumbers.Count, called, waiting);
    }).ToList();

    public static int TvRows(int called) => Math.Max(1, 6 - called * 2);
}

// Alur 9 "Antrean": holds a free PC for the first person in line of its class.
// The rules run once per second inside the session ticker (same lock, same database context), so every way a PC
// becomes free is covered: logout, grace end, forced logout, moved away, PC connects, "Perlu dicek" cleared, void.
// All changes go through the write lock: one PC is never held for two people, one person never holds two PCs
// (and a unique database index says the same).
public sealed class QueueService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock,
    HeartbeatMonitor heartbeats, PcLive live, OpenPayments openPayments, AgentService agents)
{
    // After an app start the PCs need a few seconds to connect again: do not send held people back to the front meanwhile.
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(30);
    public const string HeldText = "PC ini sedang ditahan untuk pelanggan yang antre. Pakai PC lain yang kosong.";

    public event Action? Changed;               // screens redraw
    public event Action<int, string>? Held;     // PC number, name: toast + sound ("Panggil orangnya!")

    public QueueSnapshot Snapshot { get; private set; } = QueueSnapshot.Empty;

    private DateTime? _lastTick, _startedAt;
    private int? _holdSeconds;
    private IReadOnlyList<PcClass>? _classes;

    // ================= checks used by the other services (no dependency on this class) =================

    // Held for someone who is NOT here yet: login, registration, direct sale and "Pindah PC" are refused on this PC.
    public static Task<string?> CalledNameAsync(WarnetDbContext db, int pcId) =>
        db.QueueEntries.Where(e => e.PcId == pcId && e.Status == QueueStatus.Called).Select(e => e.Name).FirstOrDefaultAsync();

    public static async Task<HashSet<int>> CalledPcIdsAsync(WarnetDbContext db, IReadOnlyCollection<int> pcIds) =>
        [.. await db.QueueEntries.Where(e => e.Status == QueueStatus.Called && e.PcId != null && pcIds.Contains(e.PcId.Value))
            .Select(e => e.PcId!.Value).ToListAsync()];

    // Held at all (called or arrived): never a target of "Pindah PC".
    public static async Task<HashSet<int>> HeldPcIdsAsync(WarnetDbContext db) =>
        [.. await db.QueueEntries.Where(e => (e.Status == QueueStatus.Called || e.Status == QueueStatus.Arrived) && e.PcId != null)
            .Select(e => e.PcId!.Value).ToListAsync()];

    // ================= the per-second rules =================

    // Called by SessionTicker after its own tick, inside the same write lock and database context.
    public async Task TickAsync(WarnetDbContext db, DateTime now, IReadOnlyCollection<int> runningPcIds, HashSet<int> waitingForPayment)
    {
        var restart = _lastTick is null;
        var elapsed = restart ? TimeSpan.Zero : now - _lastTick!.Value;
        if (elapsed > TimeSpan.FromSeconds(10)) elapsed = TimeSpan.Zero;   // the app was paused: not a payment dialog
        _lastTick = now;
        var run = await RunAsync(db, now, runningPcIds.ToHashSet(), waitingForPayment, elapsed, restart);
        await db.SaveChangesAsync();
        Publish(run);
    }

    // Tests: one tick of the queue alone.
    public async Task TickOnceAsync()
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = Now;
        await TickAsync(db, now, await RunningPcIdsAsync(db), await AgentService.PcsWaitingForPaymentAsync(db, now));
    }

    // ================= operator actions =================

    public async Task<string> AddAsync(OperatorSession op, string? name, string? phone, int classId, QueueSource source)
    {
        var who = Who(op);
        if (QueueRules.NameError(name) is { } nameError) throw new InvalidOperationException(nameError);
        if (QueueRules.PhoneError(phone) is { } phoneError) throw new InvalidOperationException(phoneError);
        return await ActAsync(async (db, now, entries) =>
        {
            var cls = (await ClassesAsync(db)).FirstOrDefault(c => c.Id == classId) ?? throw new InvalidOperationException("Pilih kelas PC.");
            var clean = QueueRules.NormalizeName(name);
            if (entries.Any(e => e.IsActive && e.PcClassId == classId && QueueRules.SameName(e.Name, clean)))
                throw new InvalidOperationException(QueueRules.DuplicateText(clean, cls.Name));
            var entry = new QueueEntry(clean, phone, classId, source, NextOrder(entries, classId), now, who.Id);
            db.QueueEntries.Add(entry);
            entries.Add(entry);
            Audit(db, now, who.Id, $"{clean} ({cls.Name}): masuk antrean, {(source == QueueSource.WhatsApp ? "WhatsApp" : "Walk-in")}");
            return entry;
        }, entry => entry.Status == QueueStatus.Called
            ? $"{entry.Name}: PC {PcNumber(entry.PcId)} langsung ditahan {QueueRules.HoldText(HoldSecondsCached)}."
            : $"{entry.Name} nomor #{Snapshot.Line(entry.PcClassId).ToList().FindIndex(i => i.Id == entry.Id) + 1} di antrean {Snapshot.ClassName(entry.PcClassId)}.");
    }

    // "SUDAH DATANG": returns the PC id (the dashboard panel of that PC opens).
    public async Task<int> ArriveAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        int pcId = 0;
        await ActAsync(async (db, now, entries) =>
        {
            var e = Find(entries, entryId);
            e.Arrive(now, await HoldSecondsAsync(db));
            pcId = e.PcId!.Value;
            Audit(db, now, who.Id, $"{e.Name}: sudah datang, PC {PcNumber(e.PcId)}");
            return e;
        });
        return pcId;
    }

    public Task<string> ExtendAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        return ActAsync(async (db, now, entries) =>
        {
            var e = Find(entries, entryId);
            var hold = await HoldSecondsAsync(db);
            e.Extend(hold);
            Audit(db, now, who.Id, $"{e.Name}: +{QueueRules.HoldText(hold)}, PC {PcNumber(e.PcId)}");
            return e;
        }, e => $"PC {PcNumber(e.PcId)} ditahan {QueueRules.HoldText(HoldSecondsCached)} lebih lama.");
    }

    // "Lewati": Terlewat, the next person is called on the same PC.
    public Task<string> SkipAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        int? pcId = null;
        return ActAsync((db, now, entries) =>
        {
            var e = Find(entries, entryId);
            pcId = e.PcId;
            e.Miss(now, "dilewati");
            Audit(db, now, who.Id, $"{e.Name}: dilewati (Terlewat), PC {PcNumber(pcId)}");
            return Task.FromResult(e);
        }, e => $"{e.Name} dilewati.", prefer: () => pcId);
    }

    // "Lepas PC ini": the person waits again at the front; the PC can be used by anyone and is not held again
    // until it has been used (a session ran on it) or the operator taps "Tahan lagi".
    public Task<string> ReleaseAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        int pcNumber = 0;
        return ActAsync(async (db, now, entries) =>
        {
            var e = Find(entries, entryId);
            var pc = await db.Pcs.SingleAsync(p => p.Id == e.PcId);
            pcNumber = pc.Number;
            e.BackToFront(FrontOrder(entries, e.PcClassId));
            pc.ReleaseFromQueue(true);
            Audit(db, now, who.Id, $"{e.Name}: PC {pc.Number:00} dilepas, kembali ke urutan depan");
            return e;
        }, e => $"PC {pcNumber:00} dilepas. {e.Name} tetap di urutan depan.");
    }

    // "Tahan lagi" on a released PC.
    public Task<string> HoldAgainAsync(OperatorSession op, int pcId)
    {
        var who = Who(op);
        int number = 0;
        return ActAsync<object?>(async (db, now, _) =>
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            number = pc.Number;
            pc.ReleaseFromQueue(false);
            Audit(db, now, who.Id, $"PC {pc.Number:00}: tahan lagi untuk antrean");
            return null;
        }, _ => $"PC {number:00} boleh ditahan lagi untuk antrean.");
    }

    // "Masukkan lagi" for Terlewat: back in line at the very end.
    public Task<string> RequeueAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        return ActAsync((db, now, entries) =>
        {
            var e = Find(entries, entryId);
            if (entries.Any(x => x.IsActive && x.PcClassId == e.PcClassId && QueueRules.SameName(x.Name, e.Name)))
                throw new InvalidOperationException(QueueRules.DuplicateText(e.Name, Snapshot.ClassName(e.PcClassId)));
            e.Requeue(now, NextOrder(entries, e.PcClassId));
            Audit(db, now, who.Id, $"{e.Name}: masuk antrean lagi (paling belakang)");
            return Task.FromResult(e);
        }, e => $"{e.Name} masuk antrean lagi, paling belakang.");
    }

    public Task<string> RemoveAsync(OperatorSession op, int entryId)
    {
        var who = Who(op);
        return ActAsync((db, now, entries) =>
        {
            var e = Find(entries, entryId);
            e.Remove(now, "dihapus operator");
            Audit(db, now, who.Id, $"{e.Name}: dihapus dari antrean");
            return Task.FromResult(e);
        }, e => $"{e.Name} dihapus dari antrean.");
    }

    // A ticket was sold from the panel of the held PC: the guard time starts again.
    public async Task RestartGuardAsync(int pcId)
    {
        await ActAsync<object?>(async (db, now, entries) =>
        {
            if (entries.FirstOrDefault(e => e.PcId == pcId && e.Status == QueueStatus.Arrived) is { } e)
                e.RestartGuard(now, await HoldSecondsAsync(db));
            return null;
        });
    }

    // Pengaturan (owner area): "Lama PC ditahan untuk antrean". For the next holds.
    public async Task SetHoldSecondsAsync(OperatorSession op, int seconds)
    {
        var who = Who(op);
        if (!QueueRules.HoldSecondsAllowed(seconds)) throw new InvalidOperationException("Pilih 3, 5, 10, atau 15 menit.");
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var old = await HoldSecondsAsync(db);
            if (old == seconds) return;
            var row = await db.Settings.SingleOrDefaultAsync(s => s.Key == Setting.QueueHoldSeconds);
            if (row is null) db.Settings.Add(new Setting(Setting.QueueHoldSeconds, seconds.ToString()));
            else row.Set(seconds.ToString());
            db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.SettingChanged,
                $"Lama PC ditahan untuk antrean: {QueueRules.HoldText(old)} -> {QueueRules.HoldText(seconds)}"));
            await db.SaveChangesAsync();
            _holdSeconds = seconds;
            Snapshot = Snapshot with { HoldSeconds = seconds };
        }
        Changed?.Invoke();
    }

    public async Task<int> HoldSecondsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await HoldSecondsAsync(db);
    }

    // "Paling cepat kosong: PC 06 · ± 25 mnt" (asked by the Antrean page now and then, not every second).
    public async Task<(int PcNumber, int Minutes)?> SoonestFreeAsync(int classId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = Now;
        (int, int)? best = null;
        long bestSeconds = long.MaxValue;
        var sessions = await db.Sessions.Where(s => s.State != SessionState.Ended && s.Paused == PauseKind.None)
            .Join(db.Pcs.Where(p => p.PcClassId == classId), s => s.PcId, p => p.Id, (s, p) => new { s, p.Number }).ToListAsync();
        foreach (var x in sessions)
        {
            var left = x.s.SecondsLeft(await SaleService.BatchesOfAsync(db, x.s, classId), now);
            if (left < bestSeconds) { bestSeconds = left; best = (x.Number, (int)Math.Max(1, Math.Ceiling(left / 60.0))); }
        }
        return best;
    }

    // TV strip, from the real Regular prices: "Paket 100 Jam Regular Rp600.000 · Hemat Rp200.000 · Khusus member".
    public async Task<string?> TvPromoAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var cls = (await ClassesAsync(db)).FirstOrDefault(c => c.Kind == SeatClass.Regular);
        if (cls is null) return null;
        var prices = await db.Packages.Where(p => p.PcClassId == cls.Id && p.Active).ToDictionaryAsync(p => p.Hours, p => p.Price);
        return prices.TryGetValue(PackagePricing.MemberOnlyHours, out var big) && prices.TryGetValue(1, out var one)
            ? QueueRules.PromoText(cls.Name, big, one) : null;
    }

    // ================= inside =================

    private sealed record RunResult(List<QueueEntry> Entries, List<Pc> Pcs, IReadOnlyList<PcClass> Classes, HashSet<int> Running,
        DateTime Now, int Hold, List<(int PcNumber, string Name)> Called);

    // One action + the hold rules, as one database transaction under the write lock.
    private async Task<string> ActAsync<T>(Func<WarnetDbContext, DateTime, List<QueueEntry>, Task<T>> action, Func<T, string>? message = null,
        Func<int?>? prefer = null)
    {
        T result;
        RunResult run;
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            var now = Now;
            var entries = await LoadAsync(db, now);
            result = await action(db, now, entries);
            await db.SaveChangesAsync();
            run = await RunAsync(db, now, await RunningPcIdsAsync(db), await AgentService.PcsWaitingForPaymentAsync(db, now),
                TimeSpan.Zero, restart: false, entries, prefer?.Invoke());
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        Publish(run);
        return message?.Invoke(result) ?? "";
    }

    private async Task<RunResult> RunAsync(WarnetDbContext db, DateTime now, HashSet<int> running, HashSet<int> waitingForPayment,
        TimeSpan elapsed, bool restart, List<QueueEntry>? loaded = null, int? preferPcId = null)
    {
        _startedAt ??= now;
        var hold = await HoldSecondsAsync(db);
        var classes = await ClassesAsync(db);
        var entries = loaded ?? await LoadAsync(db, now);
        var pcs = await db.Pcs.OrderBy(p => p.Number).ToListAsync();
        var pcById = pcs.ToDictionary(p => p.Id);
        var called = new List<(int, string)>();
        var graceOver = now - _startedAt.Value >= StartupGrace;

        // End of the business day: the active queue is cleared (rows stay as history).
        foreach (var e in entries.Where(e => e.IsActive && QueueRules.DayIsOver(e.CreatedAtUtc, now)))
        {
            e.Remove(now, "tutup hari", endOfDay: true);
            Audit(db, now, null, $"{e.Name}: antrean dikosongkan (tutup hari)");
        }

        // The app was closed: an expired hold gets a fresh one (never everyone Terlewat at once).
        if (restart)
            foreach (var e in entries.Where(e => e.HoldsPc))
                if (e.FreshHoldAfterRestart(now, hold)) Audit(db, now, null, $"{e.Name}: aplikasi dibuka lagi, PC {pcById[e.PcId!.Value].Number:00} ditahan lagi");

        // A released PC was used: it may be held for the queue again.
        foreach (var pc in pcs.Where(p => p.QueueReleased && running.Contains(p.Id))) pc.ReleaseFromQueue(false);

        bool Busy(int pcId) => agents.HasMemberOnScreen(pcId) || waitingForPayment.Contains(pcId) || openPayments.IsOpen(pcId);
        bool Online(int pcId) => heartbeats.IsOnline(pcId) && !live.IsOff(pcId) && !live.IsRestarting(pcId);
        bool Usable(Pc pc) => !pc.NeedsCheck && !live.IsOff(pc.Id) && !live.IsRestarting(pc.Id) && (heartbeats.IsOnline(pc.Id) || !graceOver);
        bool CanHold(Pc pc) => !running.Contains(pc.Id) && Online(pc.Id) && !pc.NeedsCheck && !pc.QueueReleased && !Busy(pc.Id)
            && !entries.Any(e => e.HoldsPc && e.PcId == pc.Id);

        void Call(QueueEntry e, Pc pc)
        {
            e.Call(pc.Id, now, hold);
            called.Add((pc.Number, e.Name));
            Audit(db, now, null, $"{e.Name} ({ClassName(classes, e.PcClassId)}): dipanggil, PC {pc.Number:00} ditahan {QueueRules.HoldText(hold)}");
        }

        foreach (var e in entries.Where(e => e.HoldsPc).ToList())
        {
            var pc = pcById[e.PcId!.Value];
            if (running.Contains(pc.Id))
            {
                if (e.Status == QueueStatus.Arrived)
                {
                    e.Finish(now);
                    Audit(db, now, null, $"{e.Name}: mulai main di PC {pc.Number:00}, antrean selesai");
                }
                else
                {
                    e.BackToFront(FrontOrder(entries, e.PcClassId));
                    Audit(db, now, null, $"{e.Name}: PC {pc.Number:00} dipakai orang lain, kembali ke urutan depan");
                }
                continue;
            }
            if (!Usable(pc))   // offline, broken, switched off, restarting: back to the front, never Terlewat
            {
                e.BackToFront(FrontOrder(entries, e.PcClassId));
                Audit(db, now, null, $"{e.Name}: PC {pc.Number:00} tidak bisa dipakai, kembali ke urutan depan");
                continue;
            }
            if (Busy(pc.Id)) e.PauseHold(elapsed);   // payment dialog / QRIS for this PC open: the timer waits
            if (e.SecondsLeft(now) > 0) continue;

            e.Miss(now, "waktu tahan habis");
            Audit(db, now, null, $"{e.Name}: tidak datang (Terlewat), PC {pc.Number:00}");
            if (CanHold(pc) && FirstWaiting(e.PcClassId) is { } next) Call(next, pc);   // the next person gets the same PC, fresh timer
        }

        QueueEntry? FirstWaiting(int classId) =>
            entries.Where(x => x.Status == QueueStatus.Waiting && x.PcClassId == classId).MinBy(x => x.Order);

        // "Lewati": the next person gets the same PC.
        if (preferPcId is { } preferId && pcById.TryGetValue(preferId, out var preferPc) && CanHold(preferPc) && FirstWaiting(preferPc.PcClassId) is { } first)
            Call(first, preferPc);

        // Free PCs -> first person in line of that class (lowest PC number first).
        foreach (var cls in classes)
        {
            var line = new Queue<QueueEntry>(entries.Where(e => e.Status == QueueStatus.Waiting && e.PcClassId == cls.Id).OrderBy(e => e.Order));
            if (line.Count == 0) continue;
            foreach (var pc in pcs.Where(p => p.PcClassId == cls.Id && CanHold(p)))
            {
                if (line.Count == 0) break;
                Call(line.Dequeue(), pc);
            }
        }
        return new RunResult(entries, pcs, classes, running, now, hold, called);
    }

    private void Publish(RunResult run)
    {
        var numbers = run.Pcs.ToDictionary(p => p.Id, p => p.Number);
        var held = run.Entries.Where(e => e.HoldsPc).Select(e => e.PcId!.Value).ToHashSet();
        var classes = run.Classes.Select(c => new QueueClass(c.Id, c.Name, c.Kind,
            run.Pcs.Where(p => p.PcClassId == c.Id && !run.Running.Contains(p.Id) && !held.Contains(p.Id) && !p.NeedsCheck
                && heartbeats.IsOnline(p.Id) && !live.IsOff(p.Id) && !live.IsRestarting(p.Id)).Select(p => p.Number).ToList())).ToList();
        var dayStart = QueueRules.DayStartUtc(run.Now);
        var items = run.Entries.Where(e => e.IsActive || (e.Status is QueueStatus.Done or QueueStatus.Missed && e.CreatedAtUtc >= dayStart))
            .Select(e => new QueueItem(e.Id, e.Name, e.Phone, e.PcClassId, e.Source, e.Status, e.PcId,
                e.PcId is { } id ? numbers.GetValueOrDefault(id) : null, e.QueuedAtUtc, e.HoldUntilUtc, e.Extended, e.EndedAtUtc, e.Order))
            .ToList();
        Snapshot = new QueueSnapshot(run.Now, run.Hold, classes, items, run.Pcs.Where(p => p.QueueReleased).Select(p => p.Id).ToHashSet());
        Changed?.Invoke();
        foreach (var (number, name) in run.Called) Held?.Invoke(number, name);
    }

    // Active entries + today's history ("Selesai hari ini", "Terlewat").
    private static async Task<List<QueueEntry>> LoadAsync(WarnetDbContext db, DateTime now)
    {
        var dayStart = QueueRules.DayStartUtc(now);
        return await db.QueueEntries
            .Where(e => e.Status == QueueStatus.Waiting || e.Status == QueueStatus.Called || e.Status == QueueStatus.Arrived || e.CreatedAtUtc >= dayStart)
            .ToListAsync();
    }

    private static async Task<HashSet<int>> RunningPcIdsAsync(WarnetDbContext db) =>
        [.. await db.Sessions.Where(s => s.State != SessionState.Ended).Select(s => s.PcId).ToListAsync()];

    private static long NextOrder(List<QueueEntry> entries, int classId) =>
        (entries.Where(e => e.PcClassId == classId && e.IsActive).Select(e => (long?)e.Order).Max() ?? 0) + 1;

    private static long FrontOrder(List<QueueEntry> entries, int classId) =>
        (entries.Where(e => e.PcClassId == classId && e.Status == QueueStatus.Waiting).Select(e => (long?)e.Order).Min() ?? 1) - 1;

    private static QueueEntry Find(List<QueueEntry> entries, int id) =>
        entries.FirstOrDefault(e => e.Id == id) ?? throw new InvalidOperationException("Antrean ini sudah tidak ada. Muat ulang halaman.");

    private int HoldSecondsCached => _holdSeconds ?? QueueRules.DefaultHoldSeconds;

    private async Task<int> HoldSecondsAsync(WarnetDbContext db)
    {
        if (_holdSeconds is { } cached) return cached;
        var raw = await db.Settings.Where(s => s.Key == Setting.QueueHoldSeconds).Select(s => s.Value).FirstOrDefaultAsync();
        _holdSeconds = int.TryParse(raw, out var v) && QueueRules.HoldSecondsAllowed(v) ? v : QueueRules.DefaultHoldSeconds;
        return _holdSeconds.Value;
    }

    private async Task<IReadOnlyList<PcClass>> ClassesAsync(WarnetDbContext db) =>
        _classes ??= await db.PcClasses.AsNoTracking().OrderBy(c => c.Id).ToListAsync();

    private static string ClassName(IReadOnlyList<PcClass> classes, int id) => classes.FirstOrDefault(c => c.Id == id)?.Name ?? "?";

    private int PcNumber(int? pcId) => pcId is { } id ? Snapshot.Items.FirstOrDefault(i => i.PcId == id)?.PcNumber ?? id : 0;

    private static void Audit(WarnetDbContext db, DateTime now, int? operatorId, string detail) =>
        db.AuditLogs.Add(new AuditLog(now, operatorId, AuditActions.Queue, detail));

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static Operator Who(OperatorSession op) =>
        op is { Operator: { } o, Shift: not null } ? o : throw new InvalidOperationException("Login dan buka shift dulu.");
}
