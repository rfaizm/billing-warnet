namespace Warnet.Core;

public enum PaymentMethod { Cash, Qris }
public enum PaymentStatus { Pending, Paid, Failed, Cancelled, Expired }

// What the customer buys.
public enum SaleKind
{
    GuestTicket,   // printed ticket (code + PIN)
    StartSession,  // operator starts a guest session on a free PC
    AddToSession,  // "Tambah Paket" for a PC that is playing
    MemberBuy,     // a member buys hours (PC or counter)
    MemberRegister, // new member account + first package (10 h or 100 h), created ONLY after payment
    Food            // Alur 8: food & drinks (FoodOrder), from the counter or a customer PC
}

// One payment (cash or QRIS) for one sale. It also remembers WHAT is bought,
// so a QRIS payment that is paid later can still be completed.
public sealed class Payment
{
    public int Id { get; private set; }
    public PaymentMethod Method { get; private set; }
    public long Amount { get; private set; }
    public PaymentStatus Status { get; private set; }
    public string? OrderId { get; private set; }       // Midtrans order_id
    public string? QrString { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }  // QRIS only
    public DateTime? PaidAtUtc { get; private set; }
    public long? CashReceived { get; private set; }
    public int OperatorId { get; private set; }
    public int ShiftId { get; private set; }

    public SaleKind Kind { get; private set; }
    public int PcClassId { get; private set; }
    public int Hours { get; private set; }
    public int? PcId { get; private set; }
    public int? SessionId { get; private set; }
    public int? TicketId { get; private set; }  // filled after a ticket was made
    public int? MemberId { get; private set; }  // MemberBuy, or MemberRegister after the account was made
    public string? Username { get; private set; }      // MemberRegister: reserved name until paid / closed
    public string? PasswordHash { get; private set; }  // MemberRegister: hash only, cleared after the account is made

    private Payment() { } // for EF Core

    public Payment(SaleKind kind, int pcClassId, int hours, long amount, PaymentMethod method,
        int operatorId, int shiftId, DateTime nowUtc, int? pcId = null, int? sessionId = null)
    {
        Kind = kind;
        PcClassId = pcClassId;
        Hours = hours;
        Amount = amount;
        Method = method;
        OperatorId = operatorId;
        ShiftId = shiftId;
        CreatedAtUtc = nowUtc;
        PcId = pcId;
        SessionId = sessionId;
        Status = PaymentStatus.Pending;
    }

    public void SetCashReceived(long received)
    {
        Cash.Change(Amount, received); // throws if too little
        CashReceived = received;
    }

    public void SetQris(string orderId, string qrString, DateTime expiresAtUtc)
    {
        OrderId = orderId;
        QrString = qrString;
        ExpiresAtUtc = expiresAtUtc;
    }

    public void SetOrderId(string orderId) => OrderId = orderId;
    public void SetSessionId(int sessionId) => SessionId = sessionId;
    public void SetTicketId(int ticketId) => TicketId = ticketId;
    public void SetMember(int memberId) => MemberId = memberId;

    // Registration: who will be created when this payment is paid.
    public void SetNewMember(string username, string passwordHash)
    {
        Username = MemberRules.Normalize(username);
        PasswordHash = passwordHash;
    }

    // The account exists now: do not keep the password hash on the payment.
    public void ClearNewMemberSecret() => PasswordHash = null;

    // Pending -> Paid, only once. Returns false if it was already paid (nothing to do again).
    public bool MarkPaid(DateTime nowUtc)
    {
        if (Status == PaymentStatus.Paid) return false;
        if (Status != PaymentStatus.Pending) throw new InvalidOperationException($"Payment is {Status}.");
        Status = PaymentStatus.Paid;
        PaidAtUtc = nowUtc;
        return true;
    }

    // Pending -> Failed / Cancelled / Expired. No income.
    public void MarkNotPaid(PaymentStatus status)
    {
        if (status is PaymentStatus.Paid or PaymentStatus.Pending) throw new ArgumentException("Use MarkPaid.");
        if (Status == PaymentStatus.Pending) Status = status;
    }
}

// CashRefund = "Uang kembali" after a QRIS line was cancelled: cash OUT of the drawer, not income.
// Free = "Atur Waktu" by the operator: Rp0, never income, cannot be cancelled.
// FnbRefund = Alur 8 "Tidak bisa disajikan" of a food order sold in an EARLIER (closed) shift: cash out of today's drawer
//             AND minus income of today's shift (the closed shift stays as it was saved).
public enum LedgerSource { BillingCash, BillingQris, FnbCash, FnbQris, CashRefund, Free, FnbRefund }

// One line of income in the cash book. Never changed or deleted (Infrastructure blocks it).
public sealed class LedgerEntry
{
    public long Id { get; private set; }
    public DateTime AtUtc { get; private set; }
    public LedgerSource Source { get; private set; }
    public long Amount { get; private set; }
    public int PaymentId { get; private set; }
    public int OperatorId { get; private set; }
    public int ShiftId { get; private set; }
    public string RefType { get; private set; } = "";  // "GuestTicket" or "Session"
    public int RefId { get; private set; }
    public string Description { get; private set; } = ""; // e.g. "Tiket Regular 6 Jam (5 Jam + 1 Jam)"
    public long? RelatedEntryId { get; private set; }     // CashRefund: the cancelled QRIS line

    // Number shown on screens and reports: "T013".
    public string DisplayNo => $"T{Id:000}";
    public bool IsRefund => Source is LedgerSource.CashRefund or LedgerSource.FnbRefund;
    public bool LowersIncome => Source == LedgerSource.FnbRefund;   // Alur 8: unserved food from a closed shift
    public bool IsCash => Source is LedgerSource.BillingCash or LedgerSource.FnbCash;
    public bool IsBilling => Source is LedgerSource.BillingCash or LedgerSource.BillingQris;
    public bool IsFree => Source == LedgerSource.Free;

    private LedgerEntry() { } // for EF Core

    // "Uang kembali": a cancelled QRIS line was paid back in cash. Reduces expected cash, NOT income.
    public static LedgerEntry Refund(LedgerEntry qrisLine, int operatorId, int shiftId, DateTime nowUtc) => new()
    {
        AtUtc = nowUtc,
        Source = LedgerSource.CashRefund,
        Amount = qrisLine.Amount,
        PaymentId = qrisLine.PaymentId,
        OperatorId = operatorId,
        ShiftId = shiftId,
        RefType = qrisLine.RefType,
        RefId = qrisLine.RefId,
        RelatedEntryId = qrisLine.Id,
        Description = $"Uang kembali {qrisLine.DisplayNo} (batal QRIS)"
    };

    // "Waktu gratis +30 menit PC 07 · Kompensasi PC error": Rp0, no payment behind it.
    public static LedgerEntry FreeTime(DateTime nowUtc, int operatorId, int shiftId, int sessionId, string description) => new()
    {
        AtUtc = nowUtc,
        Source = LedgerSource.Free,
        Amount = 0,
        OperatorId = operatorId,
        ShiftId = shiftId,
        RefType = "Session",
        RefId = sessionId,
        Description = description
    };

    // Alur 8 "Tidak bisa disajikan": money back in cash in the OPEN shift (the sale may be from an earlier shift).
    // closedShift = the sale is from an earlier, closed shift: then this line also lowers today's income.
    public static LedgerEntry FoodRefund(LedgerEntry saleLine, int operatorId, int shiftId, DateTime nowUtc, string orderNo, bool closedShift) => new()
    {
        AtUtc = nowUtc,
        Source = closedShift ? LedgerSource.FnbRefund : LedgerSource.CashRefund,
        Amount = saleLine.Amount,
        PaymentId = saleLine.PaymentId,
        OperatorId = operatorId,
        ShiftId = shiftId,
        RefType = saleLine.RefType,
        RefId = saleLine.RefId,
        RelatedEntryId = saleLine.Id,
        Description = $"Uang kembali {orderNo} (tidak disajikan{(closedShift ? ", dijual di shift lalu" : "")})"
    };

    public LedgerEntry(DateTime atUtc, Payment payment, string refType, int refId, string description)
    {
        AtUtc = atUtc;
        Source = payment.Kind == SaleKind.Food
            ? (payment.Method == PaymentMethod.Cash ? LedgerSource.FnbCash : LedgerSource.FnbQris)
            : (payment.Method == PaymentMethod.Cash ? LedgerSource.BillingCash : LedgerSource.BillingQris);
        Amount = payment.Amount;
        PaymentId = payment.Id;
        OperatorId = payment.OperatorId;
        ShiftId = payment.ShiftId;
        RefType = refType;
        RefId = refId;
        Description = description;
    }
}


// A cancelled ("dibatalkan") ledger line. The line itself is never changed; this row says it was voided.
public sealed class LedgerVoid
{
    public long Id { get; private set; }
    public long LedgerEntryId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int OperatorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string? Note { get; private set; }

    private LedgerVoid() { } // for EF Core

    public LedgerVoid(long ledgerEntryId, DateTime atUtc, int operatorId, string reason, string? note)
    {
        LedgerEntryId = ledgerEntryId;
        AtUtc = atUtc;
        OperatorId = operatorId;
        Reason = reason;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}

public static class VoidReasons
{
    public const string WrongPackage = "Salah pilih paket";
    public const string WrongClass = "Salah kelas PC";
    public const string CustomerCancelled = "Pelanggan batal";
    public const string Other = "Lainnya";
    public static readonly string[] All = [WrongPackage, WrongClass, CustomerCancelled, Other];
    public const string PcDidNotStart = "PC tidak menyala";   // Alur 6d: waiting session cancelled (no owner PIN)
    public const string NotServedPrefix = "Tidak disajikan";   // Alur 8: food order not served (not income, shown with this mark)

    // null = OK. "Lainnya" needs a note of at least 3 letters.
    public static string? Error(string? reason, string? note)
    {
        if (reason is null || !All.Contains(reason)) return "Pilih alasan pembatalan.";
        if (reason == Other && (note ?? "").Trim().Length < 3) return "Tulis catatan (minimal 3 huruf).";
        return null;
    }
}

public static class Cash
{
    // Kembalian (change). Less money than the price is not allowed.
    public static long Change(long price, long received)
    {
        if (received < price) throw new ArgumentException("Uang diterima kurang dari harga.");
        return received - price;
    }
}
