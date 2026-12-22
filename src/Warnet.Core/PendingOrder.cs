namespace Warnet.Core;

public enum OrderStatus { Pending, Accepted, Rejected, Expired, Cancelled }

// What the cash order is for.
public enum OrderKind
{
    TopUp,          // "Tambah Waktu" for the session on the PC (guest / ticket / member)
    MemberBuy,      // a member buys a package (maybe not playing yet)
    MemberRegister  // a new member account + 10 h / 100 h; the username is reserved while open
}

// "Bayar Tunai" from the PC: the PC shows a 4-digit code, the guest pays at the counter,
// the operator taps TERIMA. Not paid within 15 minutes -> expired.
public sealed class PendingOrder
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public int Id { get; private set; }
    public string Code { get; private set; } = "";   // 4 digits, unique among pending orders
    public OrderKind Kind { get; private set; }
    public int PcId { get; private set; }
    public int? SessionId { get; private set; }
    public int? MemberId { get; private set; }
    public string? Username { get; private set; }       // MemberRegister: reserved username
    public string? PasswordHash { get; private set; }   // MemberRegister: hash only, cleared when closed
    public int PcClassId { get; private set; }
    public int Hours { get; private set; }
    public long Amount { get; private set; }          // price when ordered
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public OrderStatus Status { get; private set; }
    public int? HandledByOperatorId { get; private set; }
    public int? PaymentId { get; private set; }
    public string? RejectReason { get; private set; }

    private PendingOrder() { } // for EF Core

    // "Pindah PC": the open cash order follows the customer.
    public void MoveToPc(int pcId) => PcId = pcId;

    public PendingOrder(string code, int pcId, int? sessionId, int pcClassId, int hours, long amount, DateTime nowUtc,
        OrderKind kind = OrderKind.TopUp, int? memberId = null, string? username = null, string? passwordHash = null)
    {
        Kind = kind;
        MemberId = memberId;
        Username = username is null ? null : MemberRules.Normalize(username);
        PasswordHash = passwordHash;
        Code = code;
        PcId = pcId;
        SessionId = sessionId;
        PcClassId = pcClassId;
        Hours = hours;
        Amount = amount;
        CreatedAtUtc = nowUtc;
        ExpiresAtUtc = nowUtc + Lifetime;
        Status = OrderStatus.Pending;
    }

    public bool IsOpen(DateTime nowUtc) => Status == OrderStatus.Pending && ExpiresAtUtc > nowUtc;

    public void Accept(int operatorId, int paymentId)
    {
        RequirePending();
        Status = OrderStatus.Accepted;
        HandledByOperatorId = operatorId;
        PaymentId = paymentId;
        PasswordHash = null;
    }

    public void Reject(int operatorId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Alasan wajib diisi.");
        RequirePending();
        Status = OrderStatus.Rejected;
        HandledByOperatorId = operatorId;
        RejectReason = reason.Trim();
        PasswordHash = null;
    }

    public void Cancel() { RequirePending(); Status = OrderStatus.Cancelled; PasswordHash = null; }
    public void Expire() { RequirePending(); Status = OrderStatus.Expired; PasswordHash = null; }

    private void RequirePending()
    {
        if (Status != OrderStatus.Pending) throw new InvalidOperationException($"Pesanan sudah {Status}.");
    }
}
