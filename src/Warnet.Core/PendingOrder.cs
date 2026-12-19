namespace Warnet.Core;

public enum OrderStatus { Pending, Accepted, Rejected, Expired, Cancelled }

// "Bayar Tunai" from the PC: the PC shows a 4-digit code, the guest pays at the counter,
// the operator taps TERIMA. Not paid within 15 minutes -> expired.
public sealed class PendingOrder
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public int Id { get; private set; }
    public string Code { get; private set; } = "";   // 4 digits, unique among pending orders
    public int PcId { get; private set; }
    public int SessionId { get; private set; }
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

    public PendingOrder(string code, int pcId, int sessionId, int pcClassId, int hours, long amount, DateTime nowUtc)
    {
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
    }

    public void Reject(int operatorId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Alasan wajib diisi.");
        RequirePending();
        Status = OrderStatus.Rejected;
        HandledByOperatorId = operatorId;
        RejectReason = reason.Trim();
    }

    public void Cancel() { RequirePending(); Status = OrderStatus.Cancelled; }
    public void Expire() { RequirePending(); Status = OrderStatus.Expired; }

    private void RequirePending()
    {
        if (Status != OrderStatus.Pending) throw new InvalidOperationException($"Pesanan sudah {Status}.");
    }
}
