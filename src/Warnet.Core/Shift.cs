namespace Warnet.Core;

// One work shift of one operator: from "Buka Shift" to "Tutup Shift".
public sealed class Shift
{
    // 5 or more wrong owner PINs in one shift = show a warning.
    public const int PinWarningLimit = 5;

    public int Id { get; private set; }
    public int OperatorId { get; private set; }
    public DateTime OpenedAtUtc { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public long OpeningCash { get; private set; }     // kas awal (money in the drawer at start)
    public long? CountedCash { get; private set; }    // money counted at close
    public long? ExpectedCash { get; private set; }   // money that should be in the drawer
    public long? Difference { get; private set; }     // counted - expected (minus = KURANG)
    public int FailedPinAttempts { get; private set; }
    public string? CloseNote { get; private set; }    // required when counted <> expected
    public DateTime? CountLockedAtUtc { get; private set; } // "KUNCI HITUNGAN" pressed: no more cash movements / voids
    public long? LockedCount { get; private set; }

    public bool IsOpen => ClosedAtUtc is null;
    public bool HasPinWarning => FailedPinAttempts >= PinWarningLimit;

    private Shift() { } // for EF Core

    // Start a new shift. Opening cash can be 0, but not negative.
    public static Shift Open(int operatorId, long openingCash, DateTime nowUtc)
    {
        if (openingCash < 0)
            throw new ArgumentOutOfRangeException(nameof(openingCash), "Opening cash cannot be negative.");
        return new Shift { OperatorId = operatorId, OpeningCash = openingCash, OpenedAtUtc = nowUtc };
    }

    // Money that should be in the drawer:
    // opening cash + cash income + Tambah Kas - Tarik Kas (cancelled ones are skipped).
    // cashIncomeTotal = Billing Tunai + F&B Tunai (QRIS is not in the drawer).
    public long CalculateExpectedCash(long cashIncomeTotal, IEnumerable<CashMovement> movements)
    {
        long total = OpeningCash + cashIncomeTotal;
        foreach (var m in movements.Where(m => !m.Voided))
            total += m.Type == CashMovementType.TopUp ? m.Amount : -m.Amount;
        return total;
    }

    public bool IsCountLocked => CountLockedAtUtc is not null;

    // Alur 7: the blind count is locked (Tutup Shift "KUNCI HITUNGAN"). Locking again keeps the first amount.
    public void LockCount(long counted, DateTime nowUtc)
    {
        if (!IsOpen) throw new InvalidOperationException("Shift sudah ditutup.");
        if (counted < 0) throw new ArgumentOutOfRangeException(nameof(counted), "Counted cash cannot be negative.");
        if (IsCountLocked) return;
        LockedCount = counted;
        CountLockedAtUtc = nowUtc;
    }

    // Count one wrong owner PIN in this shift.
    public void RecordFailedPin() => FailedPinAttempts++;

    // Close the shift with the counted money. Saves the difference.
    // (The "Tutup Shift" screen comes in Alur 5.)
    public void Close(long countedCash, long expectedCash, DateTime nowUtc, string? note = null)
    {
        if (!IsOpen) throw new InvalidOperationException("Shift is already closed.");
        if (countedCash < 0)
            throw new ArgumentOutOfRangeException(nameof(countedCash), "Counted cash cannot be negative.");

        CountedCash = countedCash;
        ExpectedCash = expectedCash;
        Difference = countedCash - expectedCash;
        CloseNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ClosedAtUtc = nowUtc;
    }
}
