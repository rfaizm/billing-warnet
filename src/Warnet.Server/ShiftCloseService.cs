using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// What the Tutup Shift page warns about before closing.
public sealed record CloseWarnings(int PendingCashOrders, int PcsPlaying, int UndeliveredFood, int WrongOwnerPins, int TransactionCount);

// Printed / previewed after closing.
public sealed record ShiftReport(
    string OperatorName, DateTime OpenedAtUtc, DateTime ClosedAtUtc, ShiftNumbers Numbers,
    long Counted, long Difference, string? Note, int WrongOwnerPins, int PcsPlaying);

// "Tutup Shift" (FR-K16): blind count, difference note, report, logout. PCs keep running.
public sealed class ShiftCloseService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    public async Task<CloseWarnings> WarningsAsync(int shiftId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var shift = await db.Shifts.SingleAsync(s => s.Id == shiftId);
        return new CloseWarnings(
            await db.PendingOrders.CountAsync(o => o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now),
            await db.Sessions.CountAsync(s => s.State != SessionState.Ended),
            0, // food orders: Alur 8
            shift.FailedPinAttempts,
            await db.LedgerEntries.CountAsync(l => l.ShiftId == shiftId && l.Source != LedgerSource.CashRefund));
    }

    // Shown only AFTER the counted amount is locked ("KUNCI HITUNGAN").
    public Task<ShiftNumbers> NumbersAsync(int shiftId) => TxNumbersAsync(shiftId);

    private async Task<ShiftNumbers> TxNumbersAsync(int shiftId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await TransactionService.NumbersAsync(db, shiftId);
    }

    // Close the operator's own open shift. Blocked while cash orders wait. Difference <> 0 needs a note.
    public async Task<ShiftReport> CloseAsync(OperatorSession op, long counted, string? note)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        var open = op.Shift ?? throw new InvalidOperationException("Tidak ada shift yang buka.");
        if (counted < 0) throw new InvalidOperationException("Uang dihitung tidak boleh minus.");

        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var shift = await db.Shifts.SingleAsync(s => s.Id == open.Id);
        if (!shift.IsOpen) throw new InvalidOperationException("Shift sudah ditutup.");
        if (shift.OperatorId != who.Id) throw new InvalidOperationException("Shift ini milik operator lain.");

        var pending = await db.PendingOrders.CountAsync(o => o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now);
        if (pending > 0) throw new InvalidOperationException($"Masih ada {pending} pesanan tunai yang menunggu. Terima atau tolak dulu.");

        var numbers = await TransactionService.NumbersAsync(db, shift.Id);
        var difference = counted - numbers.Expected;
        if (difference != 0 && string.IsNullOrWhiteSpace(note))
            throw new InvalidOperationException("Ada selisih. Tulis catatan dulu (kenapa uangnya kurang / lebih).");

        shift.Close(counted, numbers.Expected, now, note);
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.ShiftClosed,
            $"dihitung {counted}, seharusnya {numbers.Expected}, selisih {difference}"));
        await db.SaveChangesAsync();

        return new ShiftReport(who.DisplayName, shift.OpenedAtUtc, now, numbers, counted, difference, shift.CloseNote,
            shift.FailedPinAttempts, await db.Sessions.CountAsync(s => s.State != SessionState.Ended));
    }

    // Text of the shift report for a 58 mm (32 chars) or 80 mm (48 chars) printer.
    public static IReadOnlyList<string> ReportLines(ShiftReport r, int paperMm = 58)
    {
        var w = paperMm >= 80 ? 48 : 32;
        var n = r.Numbers;
        var lines = new List<string> { Center("C3NeT", w), Center("LAPORAN TUTUP SHIFT", w), new('-', w) };
        void Row(string label, string value) =>
            lines.Add(label.Length + 1 + value.Length <= w ? label + value.PadLeft(w - label.Length) : $"{label}\n{value.PadLeft(w)}");
        Row("Operator", r.OperatorName);
        Row("Buka", Fmt.ToJakarta(r.OpenedAtUtc).ToString("dd-MM-yyyy HH:mm"));
        Row("Tutup", Fmt.ToJakarta(r.ClosedAtUtc).ToString("dd-MM-yyyy HH:mm"));
        lines.Add(new string('-', w));
        Row("Billing Tunai", Fmt.Rp(n.BillingCash));
        Row("Billing QRIS", Fmt.Rp(n.BillingQris));
        Row("F&B Tunai", Fmt.Rp(n.FnbCash));
        Row("F&B QRIS", Fmt.Rp(n.FnbQris));
        Row("Total pemasukan", Fmt.Rp(n.Total));
        Row("Transaksi", $"{n.Count} ({n.VoidedCount} batal)");
        lines.Add(new string('-', w));
        Row("Kas awal", Fmt.Rp(n.OpeningCash));
        Row("Tunai masuk", "+" + Fmt.Rp(n.CashIn));
        Row("Uang kembali", "-" + Fmt.Rp(n.CashOut));
        Row("Tarik/Tambah Kas", Fmt.Rp(n.CashMovements));
        Row("Kas seharusnya", Fmt.Rp(n.Expected));
        Row("Uang dihitung", Fmt.Rp(r.Counted));
        Row("Selisih", r.Difference == 0 ? "PAS" : (r.Difference > 0 ? "LEBIH " : "KURANG ") + Fmt.Rp(Math.Abs(r.Difference)));
        if (r.Note is not null) { lines.Add("Catatan:"); lines.AddRange(Wrap(r.Note, w)); }
        if (r.WrongOwnerPins > 0) lines.Add($"! PIN owner salah: {r.WrongOwnerPins}x");
        lines.Add(new string('-', w));
        lines.Add(Center($"PC masih dipakai: {r.PcsPlaying}", w));
        return lines.SelectMany(l => l.Split('\n')).ToList();
    }

    private static string Center(string text, int w) =>
        text.Length >= w ? text[..w] : text.PadLeft((w + text.Length) / 2).PadRight(w);

    private static IEnumerable<string> Wrap(string text, int w)
    {
        // Break at spaces; a single word longer than the line is cut.
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > w) { yield return line; line = ""; }
            line = line.Length == 0 ? word : line + " " + word;
            while (line.Length > w) { yield return line[..w]; line = line[w..]; }
        }
        if (line.Length > 0) yield return line;
    }
}
