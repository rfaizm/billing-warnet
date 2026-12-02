namespace Warnet.Core;

/// <summary>
/// One operator's working period, closed with a cash count (PRD FR-K5).
/// All money is rupiah as long.
/// </summary>
public sealed class Shift
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid OperatorId { get; }
    public DateTimeOffset OpenedAt { get; }

    /// <summary>Cash in the drawer when the shift starts.</summary>
    public long OpeningCash { get; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Cash the operator counted at close.</summary>
    public long? CountedCash { get; private set; }

    /// <summary>OpeningCash + all cash ledger entries of this shift.</summary>
    public long? ExpectedCash { get; private set; }

    /// <summary>CountedCash - ExpectedCash. Positive = over (lebih), negative = short (kurang).</summary>
    public long? Difference { get; private set; }

    public bool IsClosed => ClosedAt is not null;

    public Shift(Guid operatorId, long openingCash, TimeProvider clock)
    {
        if (openingCash < 0)
            throw new ArgumentOutOfRangeException(nameof(openingCash), "Opening cash cannot be negative.");

        OperatorId = operatorId;
        OpeningCash = openingCash;
        OpenedAt = clock.GetUtcNow();
    }

    /// <summary>
    /// Closes the shift. <paramref name="entries"/> can contain entries of other shifts
    /// and QRIS entries; only this shift's cash entries are counted. Voids count too
    /// (they are negative), so a voided cash sale is not expected in the drawer.
    /// </summary>
    public void Close(long countedCash, IEnumerable<LedgerEntry> entries, TimeProvider clock)
    {
        if (IsClosed)
            throw new InvalidOperationException("Shift is already closed.");
        if (countedCash < 0)
            throw new ArgumentOutOfRangeException(nameof(countedCash), "Counted cash cannot be negative.");

        var cashIn = entries.Where(e => e.ShiftId == Id && e.IsCash).Sum(e => e.Amount);

        ExpectedCash = OpeningCash + cashIn;
        CountedCash = countedCash;
        Difference = countedCash - ExpectedCash;
        ClosedAt = clock.GetUtcNow();
    }
}
