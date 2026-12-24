using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record VoidInfo(DateTime AtUtc, string OperatorName, string Reason, string? Note);

// One row of the Transaksi page.
public sealed record TxRow(
    long Id, string No, DateTime AtUtc, string Description, LedgerSource Source, string SourceText,
    string OperatorName, long Amount, bool IsRefund, int ShiftId, bool ShiftOpen, VoidInfo? Void)
{
    public bool IsFree => Source == LedgerSource.Free;   // "Atur Waktu": Rp0, not income, cannot be cancelled
}

// Before cancelling: allowed or not, and what will happen.
public sealed record VoidPreview(TxRow Row, string? Refused, IReadOnlyList<string> Effects)
{
    public bool Allowed => Refused is null;
}

// Money of one shift (only for the shift close and the owner).
public sealed record ShiftNumbers(
    long OpeningCash, long BillingCash, long BillingQris, long FnbCash, long FnbQris, long Total,
    int Count, int VoidedCount, long CashIn, long CashOut, long CashMovements, long Expected,
    long CashTopUp = 0, long CashWithdraw = 0,   // Alur 7: Tambah Kas / Tarik Kas (not voided). CashMovements = TopUp - Withdraw
    long FnbRefund = 0);                         // Alur 8: unserved food sold in an earlier shift (already taken off Total)

// The cash book: list, shift numbers, cancel a line (void).
public sealed class TransactionService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, OwnerPinService ownerPin, WriteLock writeLock)
{
    public static string SourceText(LedgerSource s) => s switch
    {
        LedgerSource.BillingCash => "Billing – Tunai",
        LedgerSource.BillingQris => "Billing – QRIS",
        LedgerSource.FnbCash => "F&B – Tunai",
        LedgerSource.FnbQris => "F&B – QRIS",
        LedgerSource.Free => "Gratis",
        LedgerSource.FnbRefund => "F&B – Uang kembali (shift lalu)",
        _ => "Uang kembali"
    };

    // Lines of one shift, or of one Jakarta day (all shifts). Newest first.
    public async Task<IReadOnlyList<TxRow>> ListAsync(int? shiftId = null, DateOnly? jakartaDay = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var q = db.LedgerEntries.AsQueryable();
        if (shiftId is { } sid) q = q.Where(l => l.ShiftId == sid);
        if (jakartaDay is { } day)
        {
            var (from, to) = DayUtc(day);
            q = q.Where(l => l.AtUtc >= from && l.AtUtc < to);
        }
        return await RowsAsync(db, await q.OrderByDescending(l => l.Id).ToListAsync());
    }

    public async Task<ShiftNumbers> NumbersAsync(int shiftId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await NumbersAsync(db, shiftId);
    }

    internal static async Task<ShiftNumbers> NumbersAsync(WarnetDbContext db, int shiftId)
    {
        var shift = await db.Shifts.SingleAsync(s => s.Id == shiftId);
        var lines = await db.LedgerEntries.Where(l => l.ShiftId == shiftId).ToListAsync();
        var ids = lines.Select(l => l.Id).ToList();
        var voided = (await db.LedgerVoids.Where(v => ids.Contains(v.LedgerEntryId)).Select(v => v.LedgerEntryId).ToListAsync()).ToHashSet();

        var income = lines.Where(l => !l.IsRefund && !l.IsFree && !voided.Contains(l.Id)).ToList();
        long Sum(LedgerSource s) => income.Where(l => l.Source == s).Sum(l => l.Amount);
        var cashIn = income.Where(l => l.IsCash).Sum(l => l.Amount);
        var cashOut = lines.Where(l => l.IsRefund).Sum(l => l.Amount);
        // Alur 7: Tarik / Tambah Kas change the drawer, not the income.
        var (topUp, withdraw) = await CashTotalsAsync(db, shiftId);
        var movements = topUp - withdraw;
        return new ShiftNumbers(
            shift.OpeningCash, Sum(LedgerSource.BillingCash), Sum(LedgerSource.BillingQris),
            Sum(LedgerSource.FnbCash), Sum(LedgerSource.FnbQris), income.Sum(l => l.Amount) - lines.Where(l => l.LowersIncome).Sum(l => l.Amount),
            lines.Count(l => !l.IsRefund), lines.Count(l => voided.Contains(l.Id)),
            cashIn, cashOut, movements, shift.OpeningCash + cashIn - cashOut + movements, topUp, withdraw,
            lines.Where(l => l.LowersIncome).Sum(l => l.Amount));
    }

    internal static async Task<(long TopUp, long Withdraw)> CashTotalsAsync(WarnetDbContext db, int shiftId)
    {
        var voidedMoves = db.CashMoveVoids.Select(v => v.CashMoveId);
        var moves = await db.CashMoves.Where(m => m.ShiftId == shiftId && !voidedMoves.Contains(m.Id)).ToListAsync();
        return (moves.Where(m => !m.IsWithdraw).Sum(m => m.Amount), moves.Where(m => m.IsWithdraw).Sum(m => m.Amount));
    }

    public async Task<VoidPreview> PreviewVoidAsync(long entryId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var entry = await db.LedgerEntries.SingleAsync(l => l.Id == entryId);
        var plan = await PlanAsync(db, entry);
        return new VoidPreview((await RowsAsync(db, [entry]))[0], plan.Refused, plan.Effects);
    }

    // Cancel a line of the OPEN shift with a reason + owner PIN. The line itself stays (marked cancelled).
    public async Task VoidAsync(OperatorSession op, long entryId, string reason, string? note, string pin)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        if (VoidReasons.Error(reason, note) is { } error) throw new InvalidOperationException(error);

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var entry = await db.LedgerEntries.SingleAsync(l => l.Id == entryId);
        var plan = await PlanAsync(db, entry);
        if (plan.Refused is not null) throw new InvalidOperationException(plan.Refused);
        if (!await ownerPin.VerifyAsync(op, pin, $"batalkan {entry.DisplayNo}"))
            throw new InvalidOperationException("PIN owner salah.");

        var now = time.GetUtcNow().UtcDateTime;
        db.LedgerVoids.Add(new LedgerVoid(entry.Id, now, who.Id, reason, note));
        foreach (var b in plan.Batches) b.VoidHours();
        plan.Ticket?.Void(now);
        if (plan.Food is { } food)   // Alur 8: stock back, order out of the active list
        {
            food.MarkVoided(now);
            var products = await db.Products.Where(p => food.Items.Select(i => i.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            if (!food.StockShort)
                foreach (var i in food.Items)
                    db.StockMovements.Add(new StockMovement(products[i.ProductId], i.Qty, StockMoveType.VoidReturn, now, who.Id, reason, note, food.No));
        }
        if (entry.Source is LedgerSource.BillingQris or LedgerSource.FnbQris)
            db.LedgerEntries.Add(LedgerEntry.Refund(entry, who.Id, entry.ShiftId, now));
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.LedgerVoided,
            $"{entry.DisplayNo} {entry.Description}, {reason}{(string.IsNullOrWhiteSpace(note) ? "" : $" ({note!.Trim()})")}"));
        await db.SaveChangesAsync();
    }

    // ---- inside ----

    private sealed record Plan(string? Refused, List<string> Effects, List<HourBatch> Batches, GuestTicket? Ticket, FoodOrder? Food = null);

    // Alur 8: a counter order (P) can be cancelled like other sales (stock comes back). PC orders (M): "Tidak bisa disajikan".
    private static async Task<Plan> FoodPlanAsync(WarnetDbContext db, LedgerEntry entry)
    {
        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.Id == entry.RefId);
        if (order.Source == FoodSource.Pc)
            return No("Pesanan makanan dari PC tidak bisa dibatalkan di sini. Pakai \"Tidak bisa disajikan\" di Pesanan Makanan.");
        if (order.Status == FoodStatus.NotServed) return No("Pesanan ini sudah ditandai tidak bisa disajikan (uangnya sudah kembali).");
        var effects = new List<string>
        {
            $"Stok kembali: {FnbRules.ItemsText(order.Items)}.",
            "Kalau makanannya sudah dibuat, kurangi lagi lewat Stok → Sesuaikan (alasan Rusak).",
            entry.Source == LedgerSource.FnbQris
                ? $"Uang {Fmt.Rp(entry.Amount)} dikembalikan TUNAI ke pelanggan. Muncul baris \"Uang kembali\" (mengurangi kas, bukan pemasukan)."
                : $"Uang {Fmt.Rp(entry.Amount)} dikembalikan ke pelanggan dari laci. Tidak dihitung sebagai pemasukan."
        };
        if (order.IsActive) effects.Add($"Pesanan {order.No} hilang dari daftar Pesanan Makanan.");
        return new Plan(null, effects, [], null, order);
    }

    private static Plan No(string reason) => new(reason, [], [], null);

    // Can this line be cancelled? Hours that were already used cannot be taken back.
    private static async Task<Plan> PlanAsync(WarnetDbContext db, LedgerEntry entry)
    {
        if (await db.LedgerVoids.AnyAsync(v => v.LedgerEntryId == entry.Id)) return No("Transaksi ini sudah dibatalkan.");
        if (entry.IsRefund) return No("Baris uang kembali tidak bisa dibatalkan.");
        if (entry.IsFree) return No("Waktu gratis tidak bisa dibatalkan. Pakai Atur Waktu (kurangi) di panel PC.");
        if (!await db.Shifts.AnyAsync(s => s.Id == entry.ShiftId && s.ClosedAtUtc == null)) return No("Shift sudah ditutup.");
        if (entry.RefType == "FoodOrder") return await FoodPlanAsync(db, entry);

        var payment = await db.Payments.SingleAsync(p => p.Id == entry.PaymentId);
        var batch = await db.HourBatches.SingleOrDefaultAsync(b => b.PaymentId == payment.Id);
        if (batch is null) return No("Jam dari transaksi ini tidak ditemukan.");
        var effects = new List<string>();
        GuestTicket? ticket = null;
        var hours = $"{payment.Hours} jam";

        if (payment.Kind == SaleKind.GuestTicket)
        {
            ticket = await db.GuestTickets.SingleAsync(t => t.Id == payment.TicketId);
            var pc = await db.Sessions.Where(s => s.TicketId == ticket.Id && s.State != SessionState.Ended)
                .Join(db.Pcs, s => s.PcId, p => p.Id, (s, p) => (int?)p.Number).FirstOrDefaultAsync();
            if (pc is { } n) return No($"Tiket {ticket.Code} sedang dipakai di PC {n:00}.");
            if (!batch.Untouched) return No($"Tiket {ticket.Code} sudah dipakai, sisa {Hm(batch.MinutesBalance)} dari {Hm(batch.MinutesInitial)}.");
            if (await db.HourBatches.AnyAsync(b => b.TicketId == ticket.Id && b.Id != batch.Id && b.MinutesBalance > 0))
                return No($"Tiket {ticket.Code} sudah punya tambahan jam. Batalkan tambahan jamnya dulu.");
            effects.Add($"Tiket {ticket.Code} tidak bisa dipakai lagi (\"Tiket ini sudah dibatalkan kasir\").");
            effects.Add($"{hours} dihapus.");
        }
        else
        {
            if (!batch.Untouched) return No($"Jam sudah dipakai, sisa {Hm(batch.MinutesBalance)} dari {Hm(batch.MinutesInitial)}.");
            var where = payment.MemberId is { } mid
                ? $"akun member {await db.Members.Where(m => m.Id == mid).Select(m => m.Username).SingleAsync()}"
                : payment.PcId is { } pcId ? $"PC {await db.Pcs.Where(p => p.Id == pcId).Select(p => p.Number).SingleAsync():00}" : "sesi";
            effects.Add($"{hours} dihapus dari {where}.");
            if (payment.Kind == SaleKind.StartSession) effects.Add("Sesi tamu di PC itu habis waktunya (masa tenggang 30 detik).");
        }

        effects.Add(entry.Source is LedgerSource.BillingQris or LedgerSource.FnbQris
            ? $"Uang {Fmt.Rp(entry.Amount)} dikembalikan TUNAI ke pelanggan. Muncul baris \"Uang kembali\" (mengurangi kas, bukan pemasukan)."
            : $"Uang {Fmt.Rp(entry.Amount)} dikembalikan ke pelanggan dari laci. Tidak dihitung sebagai pemasukan.");
        return new Plan(null, effects, [batch], ticket);
    }

    private static async Task<IReadOnlyList<TxRow>> RowsAsync(WarnetDbContext db, List<LedgerEntry> lines)
    {
        var ids = lines.Select(l => l.Id).ToList();
        var voids = await db.LedgerVoids.Where(v => ids.Contains(v.LedgerEntryId)).ToDictionaryAsync(v => v.LedgerEntryId);
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var open = (await db.Shifts.Where(s => s.ClosedAtUtc == null).Select(s => s.Id).ToListAsync()).ToHashSet();
        return lines.Select(l => new TxRow(
            l.Id, l.DisplayNo, l.AtUtc, l.Description, l.Source, SourceText(l.Source),
            names.GetValueOrDefault(l.OperatorId, "?"), l.Amount, l.IsRefund, l.ShiftId, open.Contains(l.ShiftId),
            voids.TryGetValue(l.Id, out var v) ? new VoidInfo(v.AtUtc, names.GetValueOrDefault(v.OperatorId, "?"), v.Reason, v.Note) : null))
            .ToList();
    }

    public static (DateTime FromUtc, DateTime ToUtc) DayUtc(DateOnly jakartaDay)
    {
        var start = DateTime.SpecifyKind(jakartaDay.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        var from = TimeZoneInfo.ConvertTimeToUtc(start, PackageValidity.Jakarta);
        return (from, from.AddDays(1));
    }

    public static string Hm(long minutes) => $"{minutes / 60} j {minutes % 60:00} m";
}
