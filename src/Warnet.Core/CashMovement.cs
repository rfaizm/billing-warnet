namespace Warnet.Core;

// Cash the owner takes out of the drawer (Withdraw = Tarik Kas)
// or puts into the drawer (TopUp = Tambah Kas). This is NOT income.
public enum CashMovementType
{
    Withdraw,
    TopUp
}

// One cash movement. Voided = cancelled, so it does not count anymore.
public sealed record CashMovement(CashMovementType Type, long Amount, bool Voided = false);

// Alur 7: one "Tarik / Tambah Kas" line saved in the database. Never changed or deleted (a void is a CashMoveVoid row).
// Not income and not expense: it only changes the money that should be in the drawer.
public sealed class CashMove
{
    public long Id { get; private set; }
    public int ShiftId { get; private set; }
    public CashMovementType Type { get; private set; }
    public long Amount { get; private set; }
    public string Reason { get; private set; } = "";
    public string? Note { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int WitnessOperatorId { get; private set; }   // operator on duty ("Saksi")
    public Guid RequestId { get; private set; }          // one form submit = one row (double click saves once)

    public string DisplayNo => $"K{Id:000}";
    public bool IsWithdraw => Type == CashMovementType.Withdraw;

    private CashMove() { } // for EF Core

    public CashMove(int shiftId, CashMovementType type, long amount, string reason, string? note, DateTime nowUtc, int witnessOperatorId, Guid requestId)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        ShiftId = shiftId;
        Type = type;
        Amount = amount;
        Reason = reason;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        AtUtc = nowUtc;
        WitnessOperatorId = witnessOperatorId;
        RequestId = requestId;
    }
}

// A cancelled cash movement ("Dibatalkan"). The movement itself stays.
public sealed class CashMoveVoid
{
    public long Id { get; private set; }
    public long CashMoveId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int OperatorId { get; private set; }
    public string Reason { get; private set; } = "";
    public string? Note { get; private set; }

    private CashMoveVoid() { } // for EF Core

    public CashMoveVoid(long cashMoveId, DateTime nowUtc, int operatorId, string reason, string? note)
    {
        CashMoveId = cashMoveId;
        AtUtc = nowUtc;
        OperatorId = operatorId;
        Reason = reason;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}

public static class CashRules
{
    public static readonly long[] QuickAmounts = [50_000, 100_000, 200_000, 500_000];
    public const string Other = "Lainnya";
    public static readonly string[] WithdrawReasons = ["Setor ke owner", "Setor ke bank", Other];
    public static readonly string[] TopUpReasons = ["Uang kembalian", Other];
    public static readonly string[] VoidReasons = ["Salah jumlah", "Salah jenis", "Tidak jadi", Other];
    public const string TooMuch = "Jumlah lebih besar dari uang yang seharusnya ada di laci. Tidak disimpan.";

    public static string[] ReasonsFor(CashMovementType t) => t == CashMovementType.Withdraw ? WithdrawReasons : TopUpReasons;
    public static string Name(CashMovementType t) => t == CashMovementType.Withdraw ? "Tarik Kas" : "Tambah Kas";

    // Fields first (before the PIN). null = OK.
    public static string? FieldError(CashMovementType type, long amount, string? reason, string? note)
    {
        if (amount <= 0) return "Isi jumlah uang (lebih dari Rp0).";
        return ReasonError(ReasonsFor(type), reason, note);
    }

    public static string? ReasonError(string[] reasons, string? reason, string? note)
    {
        if (reason is null || !reasons.Contains(reason)) return "Pilih alasan.";
        if (reason == Other && (note ?? "").Trim().Length < 3) return "Tulis catatan (minimal 3 huruf).";
        return null;
    }

    public static string Text(string reason, string? note) => string.IsNullOrWhiteSpace(note) ? reason : $"{reason} ({note.Trim()})";
}
