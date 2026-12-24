using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record CashMoveRow(
    long Id, string No, DateTime AtUtc, CashMovementType Type, string Reason, string? Note, string Witness, long Amount, VoidInfo? Void)
{
    public string TypeName => CashRules.Name(Type);
    public string ReasonText => CashRules.Text(Reason, Note);
}

// Alur 7 "Tarik / Tambah Kas": money the owner takes out of / puts into the drawer. Owner PIN, operator on duty = witness.
// Check order: fields, then PIN, then amount. Check + save happen under one lock (no double save, never below zero).
public sealed class CashService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, OwnerPinService ownerPin, WriteLock writeLock)
{
    public async Task<IReadOnlyList<CashMoveRow>> ListAsync(int shiftId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await RowsAsync(db, await db.CashMoves.Where(m => m.ShiftId == shiftId).OrderByDescending(m => m.Id).ToListAsync());
    }

    // requestId: one per form submit. The same id again (double click) returns the row saved the first time.
    public async Task<CashMoveRow> SaveAsync(OperatorSession op, CashMovementType type, long amount, string? reason, string? note, string? pin, Guid requestId)
    {
        var (who, open) = Who(op);
        if (CashRules.FieldError(type, amount, reason, note) is { } error) throw new InvalidOperationException(error);

        await using (var db0 = await dbFactory.CreateDbContextAsync())
            if (await db0.CashMoves.SingleOrDefaultAsync(m => m.RequestId == requestId) is { } same) return (await RowsAsync(db0, [same]))[0];
        if (!await ownerPin.VerifyAsync(op, pin, $"{CashRules.Name(type)} {amount}")) throw new InvalidOperationException("PIN owner salah.");

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.CashMoves.SingleOrDefaultAsync(m => m.RequestId == requestId) is { } done) return (await RowsAsync(db, [done]))[0];
        var shift = await OpenShiftAsync(db, open.Id);
        if (type == CashMovementType.Withdraw && amount > (await TransactionService.NumbersAsync(db, shift.Id)).Expected)
            throw new InvalidOperationException(CashRules.TooMuch);   // the expected amount is NOT shown (blind count)

        var now = time.GetUtcNow().UtcDateTime;
        var move = new CashMove(shift.Id, type, amount, reason!, note, now, who.Id, requestId);
        db.CashMoves.Add(move);
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.CashMoved, $"{move.DisplayNo} {CashRules.Name(type)} {amount}, {CashRules.Text(move.Reason, move.Note)}"));
        await db.SaveChangesAsync();
        return (await RowsAsync(db, [move]))[0];
    }

    // "Batalkan": reason + owner PIN again. The line stays (struck through). Only while the shift is open and the count is not locked.
    public async Task<CashMoveRow> VoidAsync(OperatorSession op, long moveId, string? reason, string? note, string? pin)
    {
        var (who, _) = Who(op);
        if (CashRules.ReasonError(CashRules.VoidReasons, reason, note) is { } error) throw new InvalidOperationException(error);
        if (!await ownerPin.VerifyAsync(op, pin, $"batalkan kas {moveId}")) throw new InvalidOperationException("PIN owner salah.");

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var move = await db.CashMoves.SingleAsync(m => m.Id == moveId);
        await OpenShiftAsync(db, move.ShiftId);
        if (await db.CashMoveVoids.AnyAsync(v => v.CashMoveId == moveId)) throw new InvalidOperationException("Sudah dibatalkan.");
        if (!move.IsWithdraw && (await TransactionService.NumbersAsync(db, move.ShiftId)).Expected - move.Amount < 0)
            throw new InvalidOperationException("Tidak bisa dibatalkan: uang yang seharusnya ada di laci akan jadi minus.");

        var now = time.GetUtcNow().UtcDateTime;
        db.CashMoveVoids.Add(new CashMoveVoid(moveId, now, who.Id, reason!, note));
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.CashMoveVoided, $"{move.DisplayNo} {CashRules.Name(move.Type)} {move.Amount}, {CashRules.Text(reason!, note)}"));
        await db.SaveChangesAsync();
        return (await RowsAsync(db, [move]))[0];
    }

    // Slip for 58 mm (32 chars) or 80 mm (48 chars) paper.
    public static IReadOnlyList<string> SlipLines(CashMoveRow r, int paperMm = 58)
    {
        var w = paperMm >= 80 ? 48 : 32;
        string Row(string l, string v) => l.Length + 1 + v.Length <= w ? l + v.PadLeft(w - l.Length) : $"{l}\n{v.PadLeft(w)}";
        string Center(string t) => t.Length >= w ? t[..w] : t.PadLeft((w + t.Length) / 2).PadRight(w);
        var lines = new List<string>
        {
            Center("C3NeT"), Center($"SLIP {r.TypeName.ToUpperInvariant()}"), new('-', w),
            Row("No", r.No), Row("Tanggal", Fmt.ToJakarta(r.AtUtc).ToString("dd-MM-yyyy HH:mm")),
            Row("Alasan", r.Reason)
        };
        if (r.Note is not null) lines.Add(Row("Catatan", r.Note));
        lines.AddRange([Row("Jumlah", Fmt.Rp(r.Amount)), Row("Saksi", r.Witness), new('-', w), "", "",
            "Owner           Operator", "", "", "(.........)     (.........)"]);
        return lines.SelectMany(l => l.Split('\n')).ToList();
    }

    private static (Operator Who, Shift Shift) Who(OperatorSession op) =>
        op is { Operator: { } o, Shift: { } s } ? (o, s) : throw new InvalidOperationException("Login dan buka shift dulu.");

    private static async Task<Shift> OpenShiftAsync(WarnetDbContext db, int shiftId)
    {
        var shift = await db.Shifts.SingleAsync(s => s.Id == shiftId);
        if (!shift.IsOpen) throw new InvalidOperationException("Shift sudah ditutup.");
        if (shift.IsCountLocked) throw new InvalidOperationException("Hitungan uang sudah dikunci di Tutup Shift. Tidak bisa tarik / tambah / batal lagi di shift ini.");
        return shift;
    }

    internal static async Task<IReadOnlyList<CashMoveRow>> RowsAsync(WarnetDbContext db, List<CashMove> moves)
    {
        var ids = moves.Select(m => m.Id).ToList();
        var voids = await db.CashMoveVoids.Where(v => ids.Contains(v.CashMoveId)).ToDictionaryAsync(v => v.CashMoveId);
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        return moves.Select(m => new CashMoveRow(m.Id, m.DisplayNo, m.AtUtc, m.Type, m.Reason, m.Note, names.GetValueOrDefault(m.WitnessOperatorId, "?"), m.Amount,
            voids.TryGetValue(m.Id, out var v) ? new VoidInfo(v.AtUtc, names.GetValueOrDefault(v.OperatorId, "?"), v.Reason, v.Note) : null)).ToList();
    }
}
