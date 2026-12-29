using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record PcLogRow(DateTime AtUtc, string OperatorName, string Action, string? Detail);
public sealed record MoveTarget(int PcId, int Number);

// What we know about each PC that is NOT in the database: restarting, switched off by the operator, apps running.
public sealed class PcLive(TimeProvider time)
{
    public static readonly TimeSpan RestartGiveUp = TimeSpan.FromMinutes(3);   // stop showing "Restart…" after this
    private readonly object _gate = new();
    private readonly Dictionary<int, DateTimeOffset> _restarting = [];
    private readonly HashSet<int> _off = [];
    private readonly Dictionary<int, List<string>> _apps = [];
    private readonly Dictionary<int, string> _versions = [];   // Alur 11: agent version from Hello
    private readonly Dictionary<int, DateTimeOffset> _waking = [];   // "Nyalakan PC" sent, PC not connected yet
    private readonly Dictionary<string, DateTimeOffset> _wokenMacs = [];   // DEV: FakeAgent asks "was I woken?"

    public void MarkRestarting(int pcId)
    {
        lock (_gate) { _restarting[pcId] = time.GetUtcNow(); _apps.Remove(pcId); }
    }

    public bool IsRestarting(int pcId)
    {
        lock (_gate) return _restarting.TryGetValue(pcId, out var at) && time.GetUtcNow() - at < RestartGiveUp;
    }

    public void MarkOff(int pcId)
    {
        lock (_gate) { _off.Add(pcId); _restarting.Remove(pcId); _apps.Remove(pcId); }
    }

    public bool IsOff(int pcId)
    {
        lock (_gate) return _off.Contains(pcId);
    }

    public void SetVersion(int pcId, string? version)
    {
        lock (_gate) { if (version is null) _versions.Remove(pcId); else _versions[pcId] = version; }
    }

    public string? VersionOf(int pcId)
    {
        lock (_gate) return _versions.GetValueOrDefault(pcId);
    }

    // The agent said Hello: the PC is on again.
    public void Connected(int pcId)
    {
        lock (_gate) { _off.Remove(pcId); _restarting.Remove(pcId); _waking.Remove(pcId); }
    }

    // Alur 6d: a wake signal was sent to this PC.
    public void MarkWaking(int pcId, string mac)
    {
        lock (_gate) { _waking[pcId] = time.GetUtcNow(); _wokenMacs[mac] = time.GetUtcNow(); }
    }

    public void StopWaking(int pcId)
    {
        lock (_gate) _waking.Remove(pcId);
    }

    public bool IsWaking(int pcId)
    {
        lock (_gate) return _waking.ContainsKey(pcId);
    }

    // No answer 3 minutes after the wake signal.
    public bool WakeTooLong(int pcId)
    {
        lock (_gate) return _waking.TryGetValue(pcId, out var at) && time.GetUtcNow() - at >= WakeOnLanPacket.WaitLimit;
    }

    // DEV (FakeAgent simulation only): true once if a wake signal was sent to this MAC in the last 5 minutes.
    public bool TakeWoken(string mac)
    {
        lock (_gate)
            return _wokenMacs.Remove(WakeOnLanPacket.Normalize(mac) ?? "", out var at) && time.GetUtcNow() - at < TimeSpan.FromMinutes(5);
    }

    // Alur 10: a short message for the PC screen ("Tersambung lagi. Waktu kamu tidak berkurang."), shown until `until`.
    private readonly Dictionary<int, (string Text, DateTimeOffset Until)> _notices = [];

    public void SetNotice(int pcId, string text, TimeSpan howLong)
    {
        lock (_gate) _notices[pcId] = (text, time.GetUtcNow() + howLong);
    }

    public string? Notice(int pcId)
    {
        lock (_gate) return _notices.TryGetValue(pcId, out var n) && n.Until > time.GetUtcNow() ? n.Text : null;
    }

    public void SetApps(int pcId, IEnumerable<string> exeNames)
    {
        var list = exeNames.Select(AppNames.Normalize).Where(n => n.Length > 0).Distinct().Order().ToList();
        lock (_gate) _apps[pcId] = list;
    }

    public IReadOnlyList<string> Apps(int pcId)
    {
        lock (_gate) return _apps.TryGetValue(pcId, out var list) ? list : [];
    }
}

// Alur 6 "Kendali PC": everything the operator can do to one PC from the dashboard panel.
// Every action needs a logged-in operator with an open shift and is written to "RIWAYAT PC INI" + the audit log.
public sealed class PcControlService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock, OwnerPinService ownerPin,
    HeartbeatMonitor heartbeats, PcLive live, AgentService agents, WakeOnLan wake)
{
    public event Action<int, AgentCommand>? CommandRequested;   // pcId, restart / shut down
    public event Action<List<string>>? BlocklistChanged;        // all PCs

    // Last actions on this PC, newest first.
    public async Task<IReadOnlyList<PcLogRow>> HistoryAsync(int pcId, int take = 5)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var rows = await db.PcActionLogs.Where(l => l.PcId == pcId).OrderByDescending(l => l.Id).Take(take).ToListAsync();
        return rows.Select(l => new PcLogRow(l.AtUtc, names.GetValueOrDefault(l.OperatorId, "?"), l.Action, l.Detail)).ToList();
    }

    // ---- Atur Waktu (free) ----

    // minutes > 0 adds free time, < 0 takes time away. Adding more than 30 min needs the owner PIN.
    public async Task<string> AdjustTimeAsync(OperatorSession op, int pcId, int minutes, string? reason, string? note, string? pin = null)
    {
        var (who, shift) = Who(op);
        if (TimeAdjust.Error(minutes, reason, note) is { } error) throw new InvalidOperationException(error);
        var why = TimeAdjust.Text(reason!, note);

        if (TimeAdjust.NeedsPin(minutes))
        {
            var n = await NumberAsync(pcId);
            if (!await ownerPin.VerifyAsync(op, pin, $"tambah waktu {minutes} menit PC {n:00}"))
                throw new InvalidOperationException("PIN owner salah.");
        }

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = Now;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var session = await RunningAsync(db, pc);
        NotWaiting(session);
        var batches = await SaleService.BatchesOfAsync(db, session, pc.PcClassId);
        string text;

        if (minutes < 0)
        {
            var take = -minutes;
            var secondsLeft = session.SecondsLeft(batches, now);
            if (take * 60L >= secondsLeft)
                throw new InvalidOperationException($"Sisa waktu cuma {Fmt.Clock(secondsLeft)}. Untuk menghentikan sesi, pakai Logout paksa.");
            // Take from the batch that expires LAST first (keeps the soon-to-expire minutes playable).
            foreach (var b in batches.Where(b => b.IsUsable(now)).OrderByDescending(b => b.ExpiresAtUtc))
            {
                var part = Math.Min(take, b.MinutesBalance);
                b.RemoveMinutes(part);
                take -= part;
                if (take == 0) break;
            }
            text = $"Kurangi waktu −{-minutes} menit PC {pc.Number:00} · {why}";
            Log(db, pc, who.Id, PcActions.SubtractTime, $"−{-minutes} menit · {why}");
        }
        else
        {
            var batch = HourBatch.Compensation(pc.PcClassId, minutes, now);
            if (session.TicketId is { } ticketId)
            {
                batch.AssignToTicket(ticketId);
                (await db.GuestTickets.SingleAsync(t => t.Id == ticketId)).IncludeBatch(batch);
            }
            else if (session.MemberId is { } memberId) batch.AssignToMember(memberId);   // goes to the member's hours
            else batch.AssignToSession(session.Id);
            db.HourBatches.Add(batch);
            session.HoursAdded([.. batches, batch], now);   // "Terkunci" (time up) -> playing again
            text = $"Waktu gratis +{minutes} menit PC {pc.Number:00} · {why}";
            Log(db, pc, who.Id, PcActions.AddTime, $"+{minutes} menit · {why}");
        }

        db.LedgerEntries.Add(LedgerEntry.FreeTime(now, who.Id, shift.Id, session.Id, text));
        await db.SaveChangesAsync();
        return minutes > 0 ? $"PC {pc.Number:00}: +{minutes} menit gratis." : $"PC {pc.Number:00}: waktu dikurangi {-minutes} menit.";
    }

    // ---- Kunci / Buka kunci ----

    public async Task<string> PauseAsync(OperatorSession op, int pcId) => await PauseOrResumeAsync(op, pcId, pause: true);
    public async Task<string> ResumeAsync(OperatorSession op, int pcId) => await PauseOrResumeAsync(op, pcId, pause: false);

    private async Task<string> PauseOrResumeAsync(OperatorSession op, int pcId, bool pause)
    {
        var (who, _) = Who(op);
        using var _lock = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var session = await RunningAsync(db, pc);
        NotWaiting(session);
        if (pause)
        {
            if (session.Paused == PauseKind.Operator) throw new InvalidOperationException("PC ini sudah dikunci.");
            session.Pause(PauseKind.Operator);
            Log(db, pc, who.Id, PcActions.Pause, "waktu berhenti");
        }
        else
        {
            if (session.Paused != PauseKind.Operator) throw new InvalidOperationException("PC ini tidak sedang dikunci.");
            session.Unpause();
            Log(db, pc, who.Id, PcActions.Resume, "waktu jalan lagi");
        }
        await db.SaveChangesAsync();
        return pause ? $"PC {pc.Number:00} dikunci. Waktu berhenti." : $"PC {pc.Number:00} dibuka. Waktu jalan lagi.";
    }

    // ---- Logout paksa ----

    public async Task<string> ForceLogoutAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        var (pc, kept) = await EndSessionAsync(pcId);
        await LogAsync(pcId, who.Id, PcActions.ForceLogout, kept);
        return $"PC {pc:00}: logout paksa. {kept}";
    }

    // ---- Restart / Matikan ----

    // In use: the clock stops until the PC is back (agent says Hello again), then the session continues.
    public async Task<string> RestartAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        if (!heartbeats.IsOnline(pcId) || live.IsOff(pcId)) throw new InvalidOperationException("PC offline. Tidak bisa restart dari sini.");
        if (live.IsRestarting(pcId)) throw new InvalidOperationException("PC ini sedang restart.");
        int number;
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            number = pc.Number;
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
            if (session is { Paused: PauseKind.None }) session.Pause(PauseKind.Restart);
            Log(db, pc, who.Id, PcActions.Restart, session is null ? "PC kosong" : "waktu berhenti sampai PC hidup lagi");
            await db.SaveChangesAsync();
        }
        live.MarkRestarting(pcId);
        CommandRequested?.Invoke(pcId, AgentCommand.Restart);
        return $"PC {number:00} sedang restart.";
    }

    // In use: the session ends like Logout paksa, then the PC goes Offline ("Dimatikan operator").
    public async Task<string> ShutdownAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        if (!heartbeats.IsOnline(pcId) || live.IsOff(pcId)) throw new InvalidOperationException("PC sudah offline.");
        var (number, kept) = await EndSessionAsync(pcId, mustBeRunning: false);
        await LogAsync(pcId, who.Id, PcActions.Shutdown, kept.Length > 0 ? kept : "PC kosong");
        live.MarkOff(pcId);
        heartbeats.Forget(pcId);
        CommandRequested?.Invoke(pcId, AgentCommand.Shutdown);
        return $"PC {number:00} dimatikan. {kept}".Trim();
    }

    // The PC (agent) connected: it is on again. A session stopped for a restart continues.
    // Alur 6d: a waiting session ("sesi tunggu") starts now, once.
    public async Task AgentConnectedAsync(int pcId)
    {
        live.Connected(pcId);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
        if (session is { Paused: PauseKind.Restart }) session.Unpause();
        else if (session is not null && session.StartWaiting(Now))
            Log(db, await db.Pcs.SingleAsync(p => p.Id == pcId), await SellerOfAsync(db, session.Id), PcActions.WaitingStarted, "waktu mulai jalan");
        else return;
        await db.SaveChangesAsync();
    }

    // ---- Alur 6d: Nyalakan PC + sesi tunggu ----

    // "NYALAKAN PC" on an Offline PC.
    public async Task<string> WakeAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        await using var db = await dbFactory.CreateDbContextAsync();
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        if (heartbeats.IsOnline(pcId) && !live.IsOff(pcId)) throw new InvalidOperationException($"PC {pc.Number:00} sudah menyala.");
        if (pc.MacAddress is null)
            throw new InvalidOperationException($"Alamat MAC PC {pc.Number:00} belum diketahui. PC harus tersambung sekali dulu (nyalakan pakai tombol power).");
        await wake.SendAsync(pc.MacAddress);
        live.MarkWaking(pcId, pc.MacAddress);
        Log(db, pc, who.Id, PcActions.Wake, $"sinyal Wake-on-LAN ke {pc.MacAddress}");
        await db.SaveChangesAsync();
        return $"Sinyal nyala dikirim ke PC {pc.Number:00}. Tunggu PC tersambung.";
    }

    // Called after every paid sale: a "sesi tunggu" sends the wake signal by itself.
    public async Task OnPaidAsync(Payment payment)
    {
        if (payment.Kind != SaleKind.StartSession || payment.SessionId is not { } sessionId) return;
        await using var db = await dbFactory.CreateDbContextAsync();
        var session = await db.Sessions.SingleAsync(s => s.Id == sessionId);
        if (!session.IsWaiting) return;
        var pc = await db.Pcs.SingleAsync(p => p.Id == session.PcId);
        Log(db, pc, payment.OperatorId, PcActions.WaitingSold, "waktu belum jalan sampai PC menyala");
        if (pc.MacAddress is { } mac)
        {
            try
            {
                await wake.SendAsync(mac);
                live.MarkWaking(pc.Id, mac);
                Log(db, pc, payment.OperatorId, PcActions.Wake, $"otomatis setelah bayar, ke {mac}");
            }
            catch (Exception ex) { Log(db, pc, payment.OperatorId, PcActions.Wake, $"gagal kirim sinyal ({ex.Message}): tekan tombol power di PC"); }
        }
        else Log(db, pc, payment.OperatorId, PcActions.Wake, "MAC belum diketahui: tekan tombol power di PC");
        await db.SaveChangesAsync();
    }

    // "Batalkan & kembalikan uang": only while the waiting session never started. No owner PIN (Alur 6d exception).
    public async Task<string> CancelWaitingAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        using var _lock = await writeLock.EnterAsync();   // same lock as AgentConnectedAsync: never both started and refunded
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = Now;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended)
            ?? throw new InvalidOperationException($"PC {pc.Number:00} tidak punya sesi tunggu.");
        if (!session.IsWaiting) throw new InvalidOperationException("PC sudah menyala, sesi sudah mulai.");

        var voided = (await db.LedgerVoids.Select(v => v.LedgerEntryId).ToListAsync()).ToHashSet();
        var lines = (await db.LedgerEntries.Where(l => l.RefType == "Session" && l.RefId == session.Id
                && (l.Source == LedgerSource.BillingCash || l.Source == LedgerSource.BillingQris)).ToListAsync())
            .Where(l => !voided.Contains(l.Id)).ToList();
        foreach (var l in lines)
            if (!await db.Shifts.AnyAsync(s => s.Id == l.ShiftId && s.ClosedAtUtc == null))
                throw new InvalidOperationException("Shift yang menjual sesi ini sudah ditutup, jadi sesi tidak bisa dibatalkan. Pelanggan menunggu: tekan Nyalakan lagi, atau Pindah ke PC lain saat ada PC kelas yang sama kosong.");

        long cash = 0, qris = 0;
        foreach (var l in lines)
        {
            db.LedgerVoids.Add(new LedgerVoid(l.Id, now, who.Id, VoidReasons.PcDidNotStart, null));
            if (l.Source == LedgerSource.BillingQris) { db.LedgerEntries.Add(LedgerEntry.Refund(l, who.Id, l.ShiftId, now)); qris += l.Amount; }
            else cash += l.Amount;
            db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.LedgerVoided, $"{l.DisplayNo} {l.Description}, {VoidReasons.PcDidNotStart}"));
        }
        var batches = await SaleService.BatchesOfAsync(db, session, pc.PcClassId);
        foreach (var b in batches) b.VoidHours();
        session.End(batches, now);
        live.StopWaking(pcId);
        var total = cash + qris;
        Log(db, pc, who.Id, PcActions.WaitingCancelled, $"{Fmt.Rp(total)} dikembalikan tunai · {VoidReasons.PcDidNotStart}");
        await db.SaveChangesAsync();
        return $"Sesi PC {pc.Number:00} dibatalkan. Kembalikan {Fmt.Rp(total)} tunai ke pelanggan"
            + (qris > 0 ? " (QRIS dikembalikan tunai dari laci)." : ".");
    }

    // Who sold this session (for the history line when the PC starts it by connecting).
    private static async Task<int> SellerOfAsync(WarnetDbContext db, int sessionId) =>
        await db.Payments.Where(p => p.SessionId == sessionId).OrderBy(p => p.Id).Select(p => (int?)p.OperatorId).FirstOrDefaultAsync() ?? 0;

    // ---- Pindah PC ----

    // Free PCs of the same class: online, no session, nobody on the saldo screen, not "Perlu dicek", not restarting.
    public async Task<IReadOnlyList<MoveTarget>> MoveTargetsAsync(int fromPcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var from = await db.Pcs.SingleAsync(p => p.Id == fromPcId);
        return await FreeSameClassAsync(db, from);
    }

    public async Task<string> MoveAsync(OperatorSession op, int fromPcId, int toPcId, string? reason, string? note)
    {
        var (who, _) = Who(op);
        if (MoveReasons.Error(reason, note) is { } error) throw new InvalidOperationException(error);
        var why = TimeAdjust.Text(reason!, note);

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var from = await db.Pcs.SingleAsync(p => p.Id == fromPcId);
        var to = await db.Pcs.SingleAsync(p => p.Id == toPcId);
        var session = await RunningAsync(db, from);   // works when the old PC is offline too
        if (!(await FreeSameClassAsync(db, from)).Any(t => t.PcId == toPcId))
            throw new InvalidOperationException($"PC {to.Number:00} tidak bisa dipakai untuk pindah (harus kosong, online, kelas sama).");

        session.MoveTo(to.Id);
        if (session.Paused == PauseKind.Restart) session.Unpause();   // the new PC is not restarting
        session.Reconnect();                                           // Alur 10: the new PC is connected
        var startsNow = session.StartWaiting(Now);                     // "sesi tunggu": the time starts on the new PC
        if (startsNow) live.StopWaking(from.Id);
        foreach (var o in await db.PendingOrders.Where(o => o.PcId == from.Id && o.Status == OrderStatus.Pending).ToListAsync())
            o.MoveToPc(to.Id);

        Log(db, from, who.Id, PcActions.MovedOut, $"ke PC {to.Number:00} · {why}");
        Log(db, to, who.Id, PcActions.MovedIn, $"dari PC {from.Number:00} · {why}");
        if (reason == MoveReasons.Broken)
        {
            from.MarkNeedsCheck(note);
            Log(db, from, who.Id, PcActions.NeedsCheck, "login ditolak sampai \"Tandai OK\"");
        }
        await db.SaveChangesAsync();
        return $"Pindah dari PC {from.Number:00} ke PC {to.Number:00}. Sisa waktu ikut pindah."
            + (reason == MoveReasons.Broken ? $" PC {from.Number:00} ditandai Perlu dicek." : "");
    }

    public async Task<string> MarkOkAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        await using var db = await dbFactory.CreateDbContextAsync();
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        if (!pc.NeedsCheck) throw new InvalidOperationException("PC ini tidak sedang ditandai Perlu dicek.");
        pc.MarkOk();
        Log(db, pc, who.Id, PcActions.MarkedOk, "PC bisa dipakai lagi");
        await db.SaveChangesAsync();
        return $"PC {pc.Number:00} OK, bisa dipakai lagi.";
    }

    // ---- Alur 10: a PC that lost its connection ----

    // "Akhiri sesi" on a disconnected PC. Member / ticket keep the time left; a guest without ticket loses it.
    // The PC may have come back while the confirm box was open: then nothing happens.
    public async Task<string> EndDisconnectedAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        using var _lock = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var session = await DisconnectedAsync(db, pc);
        var left = Fmt.Clock(session.SecondsLeft(await SaleService.BatchesOfAsync(db, session, pc.PcClassId), Now));
        var kept = session.TicketId is not null ? $"Sisa {left} tetap di tiket." : session.MemberId is not null ? $"Sisa {left} tetap di akun member." : $"Sisa waktu tamu ({left}) hangus.";
        await ConnectionService.EndAsync(db, session, Now);
        Log(db, pc, who.Id, PcActions.EndedDisconnected, kept);
        await db.SaveChangesAsync();
        return $"Sesi PC {pc.Number:00} diakhiri. {kept}";
    }

    // "Jadikan tiket" for a guest without ticket on a disconnected PC: a Rp0 replacement ticket with the time left
    // (same class, valid at least 24 hours). Not a sale: no payment, no income, no cash; written to the audit log.
    // The hours themselves move to the ticket (nothing is sold or used twice in the reports).
    public async Task<(TicketDocument Doc, int TicketId)> MakeReplacementTicketAsync(OperatorSession op, int pcId)
    {
        var (who, _) = Who(op);
        using var _lock = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var now = Now;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var session = await DisconnectedAsync(db, pc);
        if (session.TicketId is not null || session.MemberId is not null)
            throw new InvalidOperationException("Jadikan tiket hanya untuk tamu tanpa tiket. Tiket / member: sisa waktu sudah tersimpan, pakai Akhiri sesi atau Pindah PC.");
        var batches = (await SaleService.BatchesOfAsync(db, session, pc.PcClassId)).Where(b => b.IsUsable(now)).ToList();
        var minutes = PcSession.MinutesLeft(batches, now);
        if (minutes == 0) throw new InvalidOperationException("Sisa waktu sudah habis. Tidak ada yang dijadikan tiket.");

        var code = TicketCodes.NewCode(c => db.GuestTickets.Any(t => t.Code == c && t.ValidUntilUtc > now));
        var pin = TicketCodes.NewPin();
        var ticket = GuestTicket.Replacement(code, PinHasher.HashPassword(null!, pin), pc.PcClassId, now, who.Id, pc.Number);
        db.GuestTickets.Add(ticket);
        await db.SaveChangesAsync();
        foreach (var b in batches)
        {
            b.AssignToTicket(ticket.Id);
            b.KeepValidUntil(now + ConnectionRules.ReplacementValidity);
            ticket.IncludeBatch(b);
        }
        foreach (var o in await db.PendingOrders.Where(o => o.PcId == pc.Id && o.Status == OrderStatus.Pending).ToListAsync()) o.Cancel();
        session.End([], now);   // the hours are on the ticket now (not cleared)
        var cls = await db.PcClasses.SingleAsync(c => c.Id == pc.PcClassId);
        var leftText = Fmt.Clock(minutes * 60L);
        Log(db, pc, who.Id, PcActions.ReplacementTicket, $"tiket {code}, {leftText}, Rp0");
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.ReplacementTicket, $"PC {pc.Number:00} -> tiket pengganti {code}, sisa {leftText}, Rp0 (bukan penjualan)"));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (new TicketDocument(code, pin, cls.Name, leftText, 0, ticket.ValidUntilUtc, who.DisplayName, now, pc.Number), ticket.Id);
    }

    private static readonly Microsoft.AspNetCore.Identity.PasswordHasher<GuestTicket> PinHasher = new();

    // The session of a PC that is disconnected right now (checked inside the write lock: a PC that came back is refused).
    private async Task<PcSession> DisconnectedAsync(WarnetDbContext db, Pc pc)
    {
        var session = await RunningAsync(db, pc);
        if (heartbeats.IsOnline(pc.Id) || !session.Disconnected) throw new InvalidOperationException(ConnectionRules.StillConnectedText);
        return session;
    }

    // ---- Blokir aplikasi (all PCs) ----

    public async Task<List<string>> BlocklistAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.BlockedApps.OrderBy(a => a.ExeName).Select(a => a.ExeName).ToListAsync();
    }

    public async Task<string> BlockAppAsync(OperatorSession op, int pcId, string exeName)
    {
        var (who, _) = Who(op);
        if (AppNames.BlockError(exeName) is { } error) throw new InvalidOperationException(error);
        var name = AppNames.Normalize(exeName);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            if (await db.BlockedApps.AnyAsync(a => a.ExeName == name)) throw new InvalidOperationException($"{name} sudah diblokir.");
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            db.BlockedApps.Add(new BlockedApp(name, Now, who.Id));
            Log(db, pc, who.Id, PcActions.BlockApp, $"{name} (semua PC)");
            await db.SaveChangesAsync();
        }
        BlocklistChanged?.Invoke(await BlocklistAsync());
        return $"{name} diblokir di semua PC.";
    }

    public async Task<string> UnblockAppAsync(OperatorSession op, int pcId, string exeName)
    {
        var (who, _) = Who(op);
        var name = AppNames.Normalize(exeName);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var row = await db.BlockedApps.SingleOrDefaultAsync(a => a.ExeName == name)
                ?? throw new InvalidOperationException($"{name} tidak ada di daftar blokir.");
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            db.BlockedApps.Remove(row);
            Log(db, pc, who.Id, PcActions.UnblockApp, $"{name} (semua PC)");
            await db.SaveChangesAsync();
        }
        BlocklistChanged?.Invoke(await BlocklistAsync());
        return $"{name} boleh dipakai lagi.";
    }

    // ---- inside ----

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static (Operator Who, Shift Shift) Who(OperatorSession op) =>
        op is { Operator: { } o, Shift: { } s } ? (o, s) : throw new InvalidOperationException("Login dan buka shift dulu.");

    private static void NotWaiting(PcSession s)
    {
        if (s.IsWaiting) throw new InvalidOperationException("Sesi belum mulai (PC belum menyala). Pakai Nyalakan lagi, Pindah ke PC lain, atau Batalkan & kembalikan uang.");
    }

    private static async Task<PcSession> RunningAsync(WarnetDbContext db, Pc pc) =>
        await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pc.Id && s.State != SessionState.Ended)
        ?? throw new InvalidOperationException($"PC {pc.Number:00} tidak sedang dipakai.");

    private async Task<IReadOnlyList<MoveTarget>> FreeSameClassAsync(WarnetDbContext db, Pc from)
    {
        var busy = (await db.Sessions.Where(s => s.State != SessionState.Ended).Select(s => s.PcId).ToListAsync()).ToHashSet();
        busy.UnionWith(await QueueService.HeldPcIdsAsync(db));   // Alur 9: held for the queue
        return (await db.Pcs.Where(p => p.Registered && p.PcClassId == from.PcClassId && p.Id != from.Id && !p.NeedsCheck).OrderBy(p => p.Number).ToListAsync())
            .Where(p => !busy.Contains(p.Id) && heartbeats.IsOnline(p.Id) && !live.IsOff(p.Id) && !live.IsRestarting(p.Id)
                && !agents.HasMemberOnScreen(p.Id))
            .Select(p => new MoveTarget(p.Id, p.Number)).ToList();
    }

    // Ends the session on the PC. Returns the PC number and what happens to the time left.
    private async Task<(int Number, string Kept)> EndSessionAsync(int pcId, bool mustBeRunning = true)
    {
        string kept;
        int number;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            number = pc.Number;
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
            if (session is null)
            {
                if (mustBeRunning) throw new InvalidOperationException($"PC {pc.Number:00} tidak sedang dipakai.");
                return (number, "");
            }
            NotWaiting(session);
            var left = Fmt.Clock(session.SecondsLeft(await SaleService.BatchesOfAsync(db, session, pc.PcClassId), Now));
            kept = session.TicketId is { } tid
                ? $"Sisa {left} tetap di tiket {await db.GuestTickets.Where(t => t.Id == tid).Select(t => t.Code).SingleAsync()}."
                : session.MemberId is { } mid
                    ? $"Sisa {left} tetap di akun member {await db.Members.Where(m => m.Id == mid).Select(m => m.Username).SingleAsync()}."
                    : $"Sisa waktu tamu ({left}) hangus.";
        }
        await agents.LogoutAsync(pcId);   // same as "Keluar" on the PC: ticket / member keep their hours
        return (number, kept);
    }

    private async Task LogAsync(int pcId, int operatorId, string action, string? detail)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        Log(db, await db.Pcs.SingleAsync(p => p.Id == pcId), operatorId, action, detail);
        await db.SaveChangesAsync();
    }

    private void Log(WarnetDbContext db, Pc pc, int operatorId, string action, string? detail)
    {
        db.PcActionLogs.Add(new PcActionLog(pc.Id, Now, operatorId, action, detail));
        db.AuditLogs.Add(new AuditLog(Now, operatorId, AuditActions.PcControl, $"PC {pc.Number:00}: {action}{(detail is null ? "" : $" · {detail}")}"));
    }

    private async Task<int> NumberAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.Where(p => p.Id == pcId).Select(p => p.Number).SingleAsync();
    }
}
