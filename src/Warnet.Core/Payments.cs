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
    MemberRegister // new member account + first package (10 h or 100 h), created ONLY after payment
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

public enum LedgerSource { BillingCash, BillingQris }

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

    private LedgerEntry() { } // for EF Core

    public LedgerEntry(DateTime atUtc, Payment payment, string refType, int refId, string description)
    {
        AtUtc = atUtc;
        Source = payment.Method == PaymentMethod.Cash ? LedgerSource.BillingCash : LedgerSource.BillingQris;
        Amount = payment.Amount;
        PaymentId = payment.Id;
        OperatorId = payment.OperatorId;
        ShiftId = payment.ShiftId;
        RefType = refType;
        RefId = refId;
        Description = description;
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
