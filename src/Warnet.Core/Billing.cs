namespace Warnet.Core;

// A printed guest ticket: login with code + PIN on a PC of this class.
public sealed class GuestTicket
{
    public int Id { get; private set; }
    public string Code { get; private set; } = "";      // 6 digits
    public string PinHash { get; private set; } = "";   // the PIN itself is never stored
    public int PcClassId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ValidUntilUtc { get; private set; } // = latest expiry of its hour batches
    public int OperatorId { get; private set; }
    public int ReprintCount { get; private set; }
    public DateTime? VoidedAtUtc { get; private set; } // cashier cancelled the sale: the ticket cannot be used
    public bool IsReplacement { get; private set; }     // Alur 10 "TIKET PENGGANTI": Rp0, the time of a disconnected guest
    public int? SourcePcNumber { get; private set; }    // replacement: the PC the time came from

    private GuestTicket() { } // for EF Core

    public GuestTicket(string code, string pinHash, int pcClassId, DateTime nowUtc, int operatorId)
    {
        Code = code;
        PinHash = pinHash;
        PcClassId = pcClassId;
        CreatedAtUtc = nowUtc;
        ValidUntilUtc = nowUtc;
        OperatorId = operatorId;
    }

    // A new batch was added: the ticket is valid until its LAST batch expires.
    public void IncludeBatch(HourBatch batch)
    {
        if (batch.ExpiresAtUtc > ValidUntilUtc) ValidUntilUtc = batch.ExpiresAtUtc;
    }

    // Alur 10: a replacement ticket (not a sale). Valid until its last batch ends.
    public static GuestTicket Replacement(string code, string pinHash, int pcClassId, DateTime nowUtc, int operatorId, int sourcePcNumber) =>
        new(code, pinHash, pcClassId, nowUtc, operatorId) { IsReplacement = true, SourcePcNumber = sourcePcNumber };

    public void CountReprint() => ReprintCount++;
    public void Void(DateTime nowUtc) => VoidedAtUtc = nowUtc;
}

public enum BatchSource { Purchase, DevSeed, Compensation, Pindahan }

// Hours from ONE purchase. Each batch has its own expiry (buying more never extends older ones).
// The owner is a guest ticket, a member, OR an operator-started session.
public sealed class HourBatch
{
    public int Id { get; private set; }
    public int? TicketId { get; private set; }
    public int? MemberId { get; private set; }
    public int? SessionId { get; private set; }
    public int PcClassId { get; private set; }
    public int MinutesInitial { get; private set; }
    public int MinutesBalance { get; private set; }
    public int MinutesExpired { get; private set; }   // lost because validity ended ("hangus")
    public int MinutesVoided { get; private set; }    // removed because the sale was cancelled
    public DateTime PurchasedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public BatchSource Source { get; private set; }
    public int? PaymentId { get; private set; }

    private HourBatch() { } // for EF Core

    // Hours bought now. Validity follows the biggest package in the split (100 h: 30 days).
    public static HourBatch Bought(int pcClassId, int hours, DateTime nowUtc, int paymentId, DateTime? expiresAtUtc = null) => new()
    {
        PcClassId = pcClassId,
        MinutesInitial = hours * 60,
        MinutesBalance = hours * 60,
        PurchasedAtUtc = nowUtc,
        ExpiresAtUtc = expiresAtUtc ?? PackageValidity.ForPurchaseUtc(hours, nowUtc),
        Source = BatchSource.Purchase,
        PaymentId = paymentId
    };

    // DEV DATA ONLY (Debug build seed): a batch with some minutes already used.
    public static HourBatch DevSeed(int memberId, int pcClassId, int packageHours, int minutesLeft, DateTime expiresAtUtc, DateTime nowUtc) => new()
    {
        MemberId = memberId,
        PcClassId = pcClassId,
        MinutesInitial = packageHours * 60,
        MinutesBalance = minutesLeft,
        PurchasedAtUtc = nowUtc,
        ExpiresAtUtc = expiresAtUtc,
        Source = BatchSource.DevSeed
    };

    // Alur 12 Data Awal: hours a customer bought BEFORE the app (no payment, no ledger line).
    public static HourBatch Pindahan(int memberId, int pcClassId, int minutesRemaining, DateTime purchasedUtc, DateTime expiresAtUtc) => new()
    {
        MemberId = memberId,
        PcClassId = pcClassId,
        MinutesInitial = minutesRemaining,
        MinutesBalance = minutesRemaining,
        PurchasedAtUtc = purchasedUtc,
        ExpiresAtUtc = expiresAtUtc,
        Source = BatchSource.Pindahan
    };

    // Alur 6 "Atur Waktu": free minutes from the operator. Not a sale; lost after 24 hours.
    public static HourBatch Compensation(int pcClassId, int minutes, DateTime nowUtc) => new()
    {
        PcClassId = pcClassId,
        MinutesInitial = minutes,
        MinutesBalance = minutes,
        PurchasedAtUtc = nowUtc,
        ExpiresAtUtc = nowUtc + TimeAdjust.FreeValidity,
        Source = BatchSource.Compensation
    };

    // Package name for screens, from the size at purchase: "10 Jam", "100 Jam", "6 Jam".
    // Alur 12 Data Awal: carried-over hours have no package here, only the remaining time at the move ("63:30 jam").
    public string PackageName => Source == BatchSource.Pindahan ? $"{MinutesInitial / 60}:{MinutesInitial % 60:00} jam" : $"{MinutesInitial / 60} Jam";

    public void AssignToTicket(int ticketId) => TicketId = ticketId;
    public void AssignToMember(int memberId) => MemberId = memberId;
    public void AssignToSession(int sessionId) => SessionId = sessionId;

    // Can still be used: has minutes and not expired.
    public bool IsUsable(DateTime nowUtc) => MinutesBalance > 0 && ExpiresAtUtc > nowUtc;

    public void TakeOneMinute()
    {
        if (MinutesBalance <= 0) throw new InvalidOperationException("Batch is empty.");
        MinutesBalance--;
    }

    // Leftover minutes are gone (e.g. operator-started session ended).
    public void Clear() => MinutesBalance = 0;

    // Alur 10: give back a minute that was charged while the PC had already lost its connection.
    public bool CanGiveBack(DateTime nowUtc) => ExpiresAtUtc > nowUtc && MinutesBalance + MinutesExpired + MinutesVoided < MinutesInitial;
    public void GiveBackMinute() => MinutesBalance++;

    // Alur 10 "Jadikan tiket": the replacement ticket is valid at least until this time (never shorter).
    public void KeepValidUntil(DateTime untilUtc)
    {
        if (untilUtc > ExpiresAtUtc) ExpiresAtUtc = untilUtc;
    }

    // Not used at all yet (a few seconds of the first minute are allowed): the sale can be cancelled.
    public bool Untouched => MinutesBalance == MinutesInitial && MinutesExpired == 0 && MinutesVoided == 0;

    // "Kurangi waktu": the operator takes minutes away (counted as removed, not as used).
    public void RemoveMinutes(int minutes)
    {
        if (minutes < 0 || minutes > MinutesBalance) throw new ArgumentOutOfRangeException(nameof(minutes));
        MinutesBalance -= minutes;
        MinutesVoided += minutes;
    }

    // The sale was cancelled: these hours are removed.
    public void VoidHours()
    {
        MinutesVoided += MinutesBalance;
        MinutesBalance = 0;
    }

    // Validity is over but minutes are left: they are lost ("hangus"), not income. Returns the minutes lost.
    public int ExpireIfDue(DateTime nowUtc)
    {
        if (MinutesBalance <= 0 || ExpiresAtUtc > nowUtc) return 0;
        var lost = MinutesBalance;
        MinutesBalance = 0;
        MinutesExpired += lost;
        return lost;
    }
}

public enum SessionState { Active, Grace, Ended }

// Why the clock of a session is stopped. Operator = "Kunci" in the panel; Restart = the PC is restarting.
// WaitingPower = Alur 6d "sesi tunggu": sold on an Offline PC, the time starts when the PC connects.
public enum PauseKind { None, Operator, Restart, WaitingPower }

// Someone playing on a PC. Server-side clock: every 60 s of active time = 1 minute taken.
public sealed class PcSession
{
    public const int GraceSeconds = 30;   // after time runs out, 30 s to buy more

    public int Id { get; private set; }
    public int PcId { get; private set; }
    public int? TicketId { get; private set; }
    public int? MemberId { get; private set; }
    public bool IsOperatorStarted { get; private set; }  // started by operator, no ticket
    public DateTime StartedAtUtc { get; private set; }
    public DateTime? EndedAtUtc { get; private set; }
    public SessionState State { get; private set; }
    public DateTime? GraceEndsAtUtc { get; private set; }
    public DateTime LastTickUtc { get; private set; }
    public long ActiveMsCarry { get; private set; }      // active time not yet charged (0..59 999 ms)
    public int? LastWarningMinutes { get; private set; } // last "time almost up" warning sent (10, 5, 1)
    public PauseKind Paused { get; private set; }         // not None: the clock does not run
    public DateTime? DisconnectedAtUtc { get; private set; } // Alur 10: the PC lost the connection (last heartbeat); the clock does not run

    public bool Disconnected => DisconnectedAtUtc is not null;

    private PcSession() { } // for EF Core

    public static PcSession StartByOperator(int pcId, DateTime nowUtc) => new()
    {
        PcId = pcId,
        IsOperatorStarted = true,
        StartedAtUtc = nowUtc,
        LastTickUtc = nowUtc,
        State = SessionState.Active
    };

    // Guest logged in on the PC with ticket code + PIN.
    public static PcSession StartWithTicket(int pcId, int ticketId, DateTime nowUtc) => new()
    {
        PcId = pcId,
        TicketId = ticketId,
        StartedAtUtc = nowUtc,
        LastTickUtc = nowUtc,
        State = SessionState.Active
    };

    // Member pressed MULAI MAIN (or registered and paid) on this PC.
    public static PcSession StartWithMember(int pcId, int memberId, DateTime nowUtc) => new()
    {
        PcId = pcId,
        MemberId = memberId,
        StartedAtUtc = nowUtc,
        LastTickUtc = nowUtc,
        State = SessionState.Active
    };

    public bool IsRunning => State != SessionState.Ended;

    public static readonly int[] WarningMinutes = [10, 5, 1];

    // "Time almost up" warnings at 10, 5 and 1 minute. Each fires ONCE.
    // Buying more time (above 10 minutes again) makes them fire again later.
    // Returns the minutes to warn about now, or null.
    // Alur 11: the minutes come from Pengaturan → Aturan (15 / 10 / 5 / 3 / 1, at least one).
    public int? TakeWarning(long secondsLeft, IReadOnlyList<int>? minutes = null)
    {
        var list = (minutes is { Count: > 0 } ? minutes : WarningMinutes).OrderDescending().ToArray();
        if (secondsLeft > list[0] * 60) { LastWarningMinutes = null; return null; }
        foreach (var m in list.Reverse())        // 1, 5, 10: smallest that applies
        {
            if (secondsLeft > m * 60 || secondsLeft <= 0) continue;
            if (LastWarningMinutes is { } last && last <= m) return null; // already warned
            LastWarningMinutes = m;
            return m;
        }
        return null;
    }

    // Usable minutes left, from the batches of this session's owner.
    public static int MinutesLeft(IEnumerable<HourBatch> batches, DateTime nowUtc) =>
        batches.Where(b => b.IsUsable(nowUtc)).Sum(b => b.MinutesBalance);

    // Seconds left to show on screen (HH:MM:SS).
    public long SecondsLeft(IEnumerable<HourBatch> batches, DateTime nowUtc) =>
        Math.Max(0, MinutesLeft(batches, nowUtc) * 60L - ActiveMsCarry / 1000);

    public int GraceSecondsLeft(DateTime nowUtc) =>
        GraceEndsAtUtc is { } end ? Math.Max(0, (int)Math.Ceiling((end - nowUtc).TotalSeconds)) : 0;

    // Called every second by the ticker.
    // paymentOpen = a payment dialog for this PC is open: grace countdown waits.
    // graceSeconds: Pengaturan → Aturan (30 s / 1 min / 2 min).
    public void Tick(IReadOnlyList<HourBatch> batches, DateTime nowUtc, bool paymentOpen, int graceSeconds = GraceSeconds)
    {
        if (State == SessionState.Ended) return;
        var elapsed = nowUtc - LastTickUtc;
        if (elapsed <= TimeSpan.Zero) return;
        LastTickUtc = nowUtc;

        if (Paused != PauseKind.None || Disconnected)   // clock stopped: nothing is charged, grace waits too
        {
            if (GraceEndsAtUtc is not null) GraceEndsAtUtc += elapsed;
            return;
        }

        if (State == SessionState.Active)
        {
            ActiveMsCarry += (long)elapsed.TotalMilliseconds;
            while (ActiveMsCarry >= 60_000 && TakeMinute(batches, nowUtc)) ActiveMsCarry -= 60_000;

            if (MinutesLeft(batches, nowUtc) == 0) StartGrace(nowUtc, graceSeconds);
            return;
        }

        // Grace: more hours bought -> play again.
        if (MinutesLeft(batches, nowUtc) > 0) { Resume(); return; }
        if (paymentOpen) { GraceEndsAtUtc += elapsed; return; }  // pause the countdown
        if (nowUtc >= GraceEndsAtUtc) End(batches, nowUtc);
    }

    // Hours were added (e.g. "Tambah Paket"): leave grace right away.
    public void HoursAdded(IReadOnlyList<HourBatch> batches, DateTime nowUtc)
    {
        if (State == SessionState.Grace && MinutesLeft(batches, nowUtc) > 0) Resume();
    }

    // The app was closed for a while: do not charge that time.
    public void ContinueAfterPause(DateTime nowUtc)
    {
        if (State == SessionState.Ended) return;
        var pause = nowUtc - LastTickUtc;
        if (pause > TimeSpan.Zero && GraceEndsAtUtc is not null) GraceEndsAtUtc += pause;
        LastTickUtc = nowUtc;
    }

    public void Pause(PauseKind kind) => Paused = kind;

    // Alur 10: the PC lost the connection at sinceUtc (its last heartbeat). It is noticed only now (15 s later):
    // the time charged in between is given back, so the customer never pays for the detection gap (max 60 s).
    public void Disconnect(DateTime sinceUtc, DateTime nowUtc, IReadOnlyList<HourBatch> batches)
    {
        if (State == SessionState.Ended || Disconnected) return;
        DisconnectedAtUtc = sinceUtc;
        var gap = TimeSpan.FromMilliseconds(Math.Clamp((LastTickUtc - sinceUtc).TotalMilliseconds, 0, 60_000));   // charged after the last heartbeat
        if (Paused != PauseKind.None) return;            // the clock was stopped anyway
        if (State == SessionState.Grace) { GraceEndsAtUtc += gap; return; }
        ActiveMsCarry -= (long)gap.TotalMilliseconds;
        while (ActiveMsCarry < 0)
        {
            var batch = batches.Where(b => b.CanGiveBack(nowUtc)).OrderBy(b => b.ExpiresAtUtc).ThenBy(b => b.PurchasedAtUtc).FirstOrDefault();
            if (batch is null) { ActiveMsCarry = 0; break; }
            batch.GiveBackMinute();
            ActiveMsCarry += 60_000;
        }
    }

    // The app started: no PC is connected yet. The time stops and the reconnect window starts now (also for a PC
    // that was already disconnected before the app closed).
    public void DisconnectAtAppStart(DateTime nowUtc)
    {
        if (State != SessionState.Ended && !IsWaiting) DisconnectedAtUtc = nowUtc;
    }

    public void Reconnect() => DisconnectedAtUtc = null;

    // Sold on an Offline PC and the PC has not connected yet: the time never ran.
    public bool IsWaiting => Paused == PauseKind.WaitingPower;

    // The PC connected: the waiting session starts now (only once).
    public bool StartWaiting(DateTime nowUtc)
    {
        if (!IsWaiting) return false;
        Paused = PauseKind.None;
        StartedAtUtc = nowUtc;
        LastTickUtc = nowUtc;
        ActiveMsCarry = 0;
        return true;
    }
    public void Unpause() => Paused = PauseKind.None;

    // "Pindah PC": the same session continues on another PC (time, ticket / member go with it).
    public void MoveTo(int pcId) => PcId = pcId;

    public void End(IReadOnlyList<HourBatch> batches, DateTime nowUtc)
    {
        Paused = PauseKind.None;
        DisconnectedAtUtc = null;
        State = SessionState.Ended;
        EndedAtUtc = nowUtc;
        GraceEndsAtUtc = null;
        // Operator-started guest: leftover hours are not kept.
        if (IsOperatorStarted) foreach (var b in batches) b.Clear();
    }

    // Take 1 minute from the batch that expires first.
    private static bool TakeMinute(IReadOnlyList<HourBatch> batches, DateTime nowUtc)
    {
        var batch = batches.Where(b => b.IsUsable(nowUtc))
            .OrderBy(b => b.ExpiresAtUtc).ThenBy(b => b.PurchasedAtUtc)
            .FirstOrDefault();
        batch?.TakeOneMinute();
        return batch is not null;
    }

    private void StartGrace(DateTime nowUtc, int graceSeconds)
    {
        State = SessionState.Grace;
        GraceEndsAtUtc = nowUtc.AddSeconds(graceSeconds);
        ActiveMsCarry = 0;
    }

    private void Resume()
    {
        State = SessionState.Active;
        GraceEndsAtUtc = null;
        ActiveMsCarry = 0;
    }
}
