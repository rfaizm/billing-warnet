namespace Warnet.Core;

/// <summary>Where the money came from (PRD FR-K2).</summary>
public enum IncomeSource
{
    BillingQris,
    BillingCash,
    FnbQris,
    FnbCash,
}

/// <summary>
/// One line in the money book (PRD section 8.10). Append-only: after it is made,
/// nothing can change it. A mistake is fixed with Void(), which makes a NEW entry.
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; }
    public DateTimeOffset CreatedAt { get; }
    public Guid OperatorId { get; }
    public Guid ShiftId { get; }
    public IncomeSource Source { get; }

    /// <summary>Rupiah. Positive for income, negative for a void.</summary>
    public long Amount { get; }

    /// <summary>Only on a void entry: the Id of the entry it cancels.</summary>
    public Guid? VoidsEntryId { get; }

    /// <summary>Only on a void entry: why it was cancelled.</summary>
    public string? VoidReason { get; }

    public bool IsCash => Source is IncomeSource.BillingCash or IncomeSource.FnbCash;

    private LedgerEntry(Guid operatorId, Guid shiftId, IncomeSource source, long amount,
        TimeProvider clock, Guid? voidsEntryId, string? voidReason)
    {
        Id = Guid.NewGuid();
        CreatedAt = clock.GetUtcNow();
        OperatorId = operatorId;
        ShiftId = shiftId;
        Source = source;
        Amount = amount;
        VoidsEntryId = voidsEntryId;
        VoidReason = voidReason;
    }

    /// <summary>Records income. Amount 0 is allowed (free hours, FR-K4).</summary>
    public static LedgerEntry Income(Guid operatorId, Guid shiftId, IncomeSource source, long amount, TimeProvider clock)
    {
        if (amount < 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "Income cannot be negative. Use Void().");

        return new LedgerEntry(operatorId, shiftId, source, amount, clock, null, null);
    }

    /// <summary>
    /// Cancels this entry by making a NEW entry with the opposite amount (FR-K1).
    /// This entry itself does not change. The void goes in the shift of the operator doing it.
    /// </summary>
    // ponytail: "already voided once?" needs all entries, so the repository checks it (M8).
    public LedgerEntry Void(string reason, Guid operatorId, Guid shiftId, TimeProvider clock)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A void needs a reason.", nameof(reason));
        if (VoidsEntryId is not null)
            throw new InvalidOperationException("A void entry cannot be voided.");

        return new LedgerEntry(operatorId, shiftId, Source, -Amount, clock, Id, reason.Trim());
    }
}
