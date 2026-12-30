using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record DailyReport(
    DateOnly Day, long Total, long Billing, long Fnb, int Count, int Voided, long CashDifference,
    IReadOnlyDictionary<string, long> PerSource, IReadOnlyDictionary<string, long> PerOperator,
    IReadOnlyList<CashMoveRow>? Moves = null);   // Alur 7: PERGERAKAN KAS of the day (voided ones too)

public sealed record ShiftRow(
    string OperatorName, DateTime OpenedAtUtc, DateTime? ClosedAtUtc, long Income, long Expected,
    long? Counted, long? Difference, string? Note,
    long TopUp = 0, long Withdraw = 0, int WrongPins = 0);   // Alur 7: Tambah / Tarik Kas, wrong owner PINs

// Alur 12: OldPart = income typed in Data Awal (Pemasukan Lama). OldData = the whole month is old data;
// Partial = the go-live month ("Sebagian data lama"): days before the app + the app.
public sealed record MonthRow(int Year, int Month, long Billing, long Fnb, bool OldData, long Other = 0, long OldPart = 0, bool Partial = false)
{
    public long Total => Billing + Fnb + Other;
    public long AppPart => Total - OldPart;
    public string Label => new DateTime(Year, Month, 1).ToString("MMM yyyy", Fmt.Id);
}

public sealed record PackageRow(string Package, int Count, long Income);

// Alur 8 "Laba F&B": sales and cost at the time of sale. Without voided / unserved orders.
public sealed record FnbProductProfit(string Name, int Qty, long Sales, long Cost)
{
    public long Profit => Sales - Cost;
}
public sealed record FnbAdjustmentRow(DateTime AtUtc, string Product, int Qty, string Reason, string? Operator, long CostValue);
public sealed record FnbProfit(long Sales, long Cost, IReadOnlyList<FnbProductProfit> PerProduct, IReadOnlyList<FnbAdjustmentRow> Adjustments)
{
    public long Profit => Sales - Cost;
}

// Minutes of hours bought in a month: sold, used, expired ("hangus"), cancelled, carried over (Data Awal, Alur 12).
public sealed record HoursRow(long SoldMinutes, long UsedMinutes, long ExpiredMinutes, long VoidedMinutes, long CarriedOverMinutes);

// Owner reports (Laporan). Income = ledger lines that are not cancelled and not "uang kembali".
public sealed class ReportService(IDbContextFactory<WarnetDbContext> dbFactory, TransactionService tx)
{
    public async Task<DailyReport> DailyAsync(DateOnly day)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = TransactionService.DayUtc(day);
        var lines = await db.LedgerEntries.Where(l => l.AtUtc >= from && l.AtUtc < to).ToListAsync();
        var voided = await VoidedIdsAsync(db, lines);
        var income = lines.Where(l => !l.IsRefund && !l.IsFree && !voided.Contains(l.Id)).ToList();
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var difference = await db.Shifts.Where(s => s.ClosedAtUtc >= from && s.ClosedAtUtc < to).SumAsync(s => s.Difference ?? 0);

        // Alur 8: unserved food sold in an earlier shift = minus income on the day of the refund (negative line).
        var lowers = lines.Where(l => l.LowersIncome).ToList();
        var signed = income.Concat(lowers).ToList();
        long Value(LedgerEntry l) => l.LowersIncome ? -l.Amount : l.Amount;
        return new DailyReport(day, signed.Sum(Value), income.Where(l => l.IsBilling).Sum(l => l.Amount),
            signed.Where(l => !l.IsBilling).Sum(Value), lines.Count(l => !l.IsRefund), voided.Count, difference,
            signed.GroupBy(l => TransactionService.SourceText(l.Source)).ToDictionary(g => g.Key, g => g.Sum(Value)),
            signed.GroupBy(l => names.GetValueOrDefault(l.OperatorId, "?")).ToDictionary(g => g.Key, g => g.Sum(Value)),
            await CashService.RowsAsync(db, await db.CashMoves.Where(m => m.AtUtc >= from && m.AtUtc < to).OrderBy(m => m.Id).ToListAsync()));
    }

    // Shifts opened on this day (Jakarta).
    public async Task<IReadOnlyList<ShiftRow>> ShiftsAsync(DateOnly day)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = TransactionService.DayUtc(day);
        var shifts = await db.Shifts.Where(s => s.OpenedAtUtc >= from && s.OpenedAtUtc < to).OrderBy(s => s.OpenedAtUtc).ToListAsync();
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var rows = new List<ShiftRow>();
        foreach (var s in shifts)
        {
            var n = await TransactionService.NumbersAsync(db, s.Id);
            rows.Add(new ShiftRow(names.GetValueOrDefault(s.OperatorId, "?"), s.OpenedAtUtc, s.ClosedAtUtc, n.Total,
                s.ExpectedCash ?? n.Expected, s.CountedCash, s.Difference, s.CloseNote, n.CashTopUp, n.CashWithdraw, s.FailedPinAttempts));
        }
        return rows;
    }

    // Income per month of a year: the app (ledger) + the old months typed in Data Awal (never mixed into the ledger).
    public async Task<IReadOnlyList<MonthRow>> MonthsAsync(int year)
    {
        var app = await AppMonthsAsync(year);
        await using var db = await dbFactory.CreateDbContextAsync();
        var prefix = $"{year:0000}-";
        var old = await db.HistoricalIncomes.Where(h => h.Month.StartsWith(prefix)).ToListAsync();
        var goLive = await StartingDataService.GoLiveAsync(db);
        var months = app.Select(m => m.Month).Union(old.Select(h => int.Parse(h.Month[5..]))).Order();
        return months.Select(month =>
        {
            var a = app.FirstOrDefault(m => m.Month == month);
            var o = old.Where(h => h.Month == StartingDataRules.MonthKey(year, month)).ToList();
            long Of(IncomeSource s) => o.Where(h => h.Source == s).Sum(h => h.Amount);
            var oldPart = o.Sum(h => h.Amount);
            var isGoLiveMonth = goLive is { } g && g.Year == year && g.Month == month;
            return new MonthRow(year, month, (a?.Billing ?? 0) + Of(IncomeSource.Billing), (a?.Fnb ?? 0) + Of(IncomeSource.Fnb),
                OldData: a is null && oldPart > 0 && !isGoLiveMonth, Other: Of(IncomeSource.Other), OldPart: oldPart,
                Partial: oldPart > 0 && (a is not null || isGoLiveMonth));
        }).ToList();
    }

    // Ledger only (daily, shift and operator reports never read Data Awal).
    private async Task<IReadOnlyList<MonthRow>> AppMonthsAsync(int year)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, _) = TransactionService.DayUtc(new DateOnly(year, 1, 1));
        var (to, _) = TransactionService.DayUtc(new DateOnly(year + 1, 1, 1));
        var lines = await db.LedgerEntries.Where(l => l.AtUtc >= from && l.AtUtc < to && l.Source != LedgerSource.CashRefund && l.Source != LedgerSource.Free).ToListAsync();
        var voided = await VoidedIdsAsync(db, lines);
        return lines.Where(l => !voided.Contains(l.Id))
            .GroupBy(l => Fmt.ToJakarta(l.AtUtc).Month)
            .OrderBy(g => g.Key)
            .Select(g => new MonthRow(year, g.Key, g.Where(l => l.IsBilling).Sum(l => l.Amount),
                g.Where(l => !l.IsBilling).Sum(l => l.LowersIncome ? -l.Amount : l.Amount), false))   // FnbRefund = minus F&B
            .ToList();
    }

    // Count + income per package sold in a month.
    public async Task<IReadOnlyList<PackageRow>> PackagesAsync(int year, int month)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = MonthUtc(year, month);
        var lines = await db.LedgerEntries.Where(l => l.AtUtc >= from && l.AtUtc < to
            && (l.Source == LedgerSource.BillingCash || l.Source == LedgerSource.BillingQris)).ToListAsync();   // hour packages only (not F&B)
        var voided = await VoidedIdsAsync(db, lines);
        var paymentIds = lines.Where(l => !voided.Contains(l.Id)).Select(l => l.PaymentId).ToList();
        var payments = await db.Payments.Where(p => paymentIds.Contains(p.Id)).ToListAsync();
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        return payments
            .GroupBy(p => $"{classes[p.PcClassId]} {p.Hours} Jam{(p.Kind is SaleKind.MemberBuy or SaleKind.MemberRegister ? " (member)" : "")}")
            .Select(g => new PackageRow(g.Key, g.Count(), g.Sum(p => p.Amount)))
            .OrderByDescending(r => r.Income).ToList();
    }

    public async Task<HoursRow> HoursAsync(int year, int month)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = MonthUtc(year, month);
        var batches = await db.HourBatches
            .Where(b => b.PurchasedAtUtc >= from && b.PurchasedAtUtc < to && b.Source == BatchSource.Purchase).ToListAsync();
        long sold = batches.Sum(b => (long)b.MinutesInitial), expired = batches.Sum(b => (long)b.MinutesExpired),
             voided = batches.Sum(b => (long)b.MinutesVoided), left = batches.Sum(b => (long)b.MinutesBalance);
        // Alur 12: hours carried over (Data Awal) entered this month, not voided. Not sold: no money in this app.
        var carried = await db.PindahanEntries.Where(e => e.CreatedAtUtc >= from && e.CreatedAtUtc < to && e.VoidedAtUtc == null)
            .SumAsync(e => (long)e.MinutesRemaining);
        return new HoursRow(sold, sold - left - expired - voided, expired, voided, carried);
    }

    // Laba F&B of one Jakarta day: paid orders (not voided, not "tidak bisa disajikan"), cost at the time of sale; plus stock adjustments.
    public async Task<FnbProfit> FnbProfitAsync(DateOnly day)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = TransactionService.DayUtc(day);
        var items = await db.FoodOrders.Where(o => o.PaidAtUtc >= from && o.PaidAtUtc < to
                && o.Status != FoodStatus.Voided && o.Status != FoodStatus.NotServed && o.Status != FoodStatus.AwaitingPayment)
            .SelectMany(o => o.Items).ToListAsync();
        var per = items.GroupBy(i => i.ProductId)
            .Select(g => new FnbProductProfit(g.First().Name, g.Sum(i => i.Qty), g.Sum(i => i.Price * i.Qty), g.Sum(i => i.Cost * i.Qty)))
            .OrderByDescending(p => p.Profit).ToList();
        var products = await db.Products.ToDictionaryAsync(p => p.Id);
        var ops = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var adjustments = (await db.StockMovements.Where(m => m.Type == StockMoveType.Adjust && m.AtUtc >= from && m.AtUtc < to).OrderBy(m => m.Id).ToListAsync())
            .Select(m => new FnbAdjustmentRow(m.AtUtc, products[m.ProductId].Name, m.Qty, FnbRules.Text(m.Reason ?? "", m.Note),
                m.OperatorId is { } o ? ops.GetValueOrDefault(o) : null, m.Qty * products[m.ProductId].CostPrice)).ToList();
        return new FnbProfit(per.Sum(p => p.Sales), per.Sum(p => p.Cost), per, adjustments);
    }

    // Excel for the owner: Documents\C3NeT\Laporan-yyyy-mm-dd.xlsx (or another folder). Returns the file path.
    public async Task<string> ExportExcelAsync(DateOnly day, string? folder = null, string? printedBy = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "C3NeT");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"Laporan-{day:yyyy-MM-dd}.xlsx");

        var daily = await DailyAsync(day);
        var lines = await tx.ListAsync(jakartaDay: day);
        var shifts = await ShiftsAsync(day);
        var packages = await PackagesAsync(day.Year, day.Month);
        var hours = await HoursAsync(day.Year, day.Month);
        var months = await MonthsAsync(day.Year);

        var printed = $"Dicetak: {Fmt.ToJakarta(DateTime.UtcNow).ToString("dd MMM yyyy HH:mm", Fmt.Id)}{(printedBy is null ? "" : $" oleh {printedBy}")}";
        var dayText = day.ToString("dd MMM yyyy", Fmt.Id);
        var monthText = new DateTime(day.Year, day.Month, 1).ToString("MMMM yyyy", Fmt.Id);
        using var wb = new XLWorkbook();

        // 1. Ringkasan: number cards on top, then income per source and per operator.
        var ws = NewSheet(wb, "Ringkasan", $"Tanggal {dayText}", printed, "#2563EB");
        (string Label, object Value, string Fill)[] cards =
        [
            ("Total pendapatan", new Money(daily.Total), "#DBEAFE"), ("Billing", new Money(daily.Billing), "#E0F2FE"),
            ("F&B", new Money(daily.Fnb), "#FCE7F3"), ("Transaksi", daily.Count, "#DCFCE7"),
            ("Dibatalkan", daily.Voided, "#FEE2E2"), ("Selisih kas", new Diff(daily.CashDifference), "#FEF3C7")
        ];
        for (var i = 0; i < cards.Length; i++)
        {
            ws.Range(4, i + 1, 5, i + 1).Style.Fill.SetBackgroundColor(XLColor.FromHtml(cards[i].Fill))
                .Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorderColor(Line);
            ws.Cell(4, i + 1).Value = cards[i].Label;
            ws.Cell(4, i + 1).Style.Font.SetFontColor(Gray).Font.SetFontSize(10);
            Put(ws.Cell(5, i + 1), cards[i].Value);
            ws.Cell(5, i + 1).Style.Font.SetBold().Font.SetFontSize(18).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left);
            ws.Column(i + 1).Width = 22;
        }
        ws.Row(5).Height = 34;
        Caption(ws, 7, 1, "Per sumber");
        Caption(ws, 7, 4, "Per operator");
        Table(ws, 8, 1, "TblSumber", ["Sumber", "Pemasukan"],
            [.. daily.PerSource.Select(kv => new object?[] { kv.Key, new Money(kv.Value) })], sum: [1]);
        Table(ws, 8, 4, "TblOperator", ["Operator", "Pemasukan"],
            [.. daily.PerOperator.Select(kv => new object?[] { kv.Key, new Money(kv.Value) })], sum: [1]);
        ws.PageSetup.SetRowsToRepeatAtTop(1, 2);

        // 2. Transaksi: every line; cancelled = gray + strikethrough, "uang kembali" = red.
        ws = NewSheet(wb, "Transaksi", $"Tanggal {dayText} · semua shift", printed, "#F97316");
        var txRows = lines.Reverse().ToList();
        int first = HeadRow + 1, last = HeadRow + txRows.Count;
        Table(ws, HeadRow, 1, "TblTransaksi", ["Waktu", "No", "Keterangan", "Sumber", "Operator", "Jumlah", "Status", "Waktu batal", "Oleh", "Alasan"],
            [.. txRows.Select(r => new object?[]
            {
                new Time(r.AtUtc), r.No, r.Description, r.SourceText, r.OperatorName, new Money(r.IsRefund ? -r.Amount : r.Amount),
                r.Void is { } vv ? (vv.Reason == VoidReasons.NotServedPrefix ? "Tidak disajikan" : "Dibatalkan") : r.IsRefund ? "Uang kembali" : r.IsFree ? "Gratis" : "Masuk",
                r.Void is { } v ? new Time(v.AtUtc) : null, r.Void?.OperatorName,   // "Waktu batal" also for "Tidak disajikan"
                r.Void is { } w ? w.Reason + (w.Note is null ? "" : $" ({w.Note})") : null
            })],
            totalLabel: "Total pemasukan (status Masuk)",
            formulas: [(5, $"SUMIFS(F{first}:F{last},G{first}:G{last},\"Masuk\")")],
            emptyNote: "Belum ada transaksi di tanggal ini.");
        for (var i = 0; i < txRows.Count; i++)
        {
            var row = ws.Range(first + i, 1, first + i, 10).Style.Font;
            if (txRows[i].Void is not null) row.SetStrikethrough().Font.SetFontColor(Gray);
            else if (txRows[i].IsRefund) row.SetFontColor(Red);
        }
        Fit(ws);

        // 3. Per shift: Selisih green (pas), red (kurang), orange (lebih).
        ws = NewSheet(wb, "Per Shift", $"Shift yang dibuka {dayText}", printed, "#16A34A");
        Table(ws, HeadRow, 1, "TblShift", ["Operator", "Buka", "Tutup", "Pendapatan", "Tambah Kas", "Tarik Kas", "Kas seharusnya", "Dihitung", "Selisih", "PIN salah", "Catatan"],
            [.. shifts.Select(s => new object?[]
            {
                s.OperatorName, new Time(s.OpenedAtUtc, DateTimeFormat), s.ClosedAtUtc is { } c ? new Time(c, DateTimeFormat) : "Masih buka",
                new Money(s.Income), new Money(s.TopUp), new Money(s.Withdraw), new Money(s.Expected), s.Counted is { } x ? new Money(x) : null,
                s.Difference is { } d ? new Diff(d) : null, s.WrongPins, PinWarning.Text(s.WrongPins) is { } warn ? $"{warn} {s.Note}".Trim() : s.Note
            })],
            sum: [3, 4, 5, 8], emptyNote: "Belum ada shift di tanggal ini.");
        for (var i = 0; i < shifts.Count; i++)
            if (shifts[i].WrongPins >= Shift.PinWarningLimit) ws.Cell(HeadRow + 1 + i, 10).Style.Font.SetBold().Font.SetFontColor(Red);
        Fit(ws);

        // 4. Per paket (this month).
        ws = NewSheet(wb, "Per Paket", $"Bulan {monthText}", printed, "#9333EA");
        Table(ws, HeadRow, 1, "TblPaket", ["Paket", "Jumlah", "Pemasukan"],
            [.. packages.Select(p => new object?[] { p.Package, p.Count, new Money(p.Income) })],
            sum: [1, 2], emptyNote: "Belum ada paket terjual bulan ini.");
        Fit(ws);

        // 5. Jam (hours bought this month).
        ws = NewSheet(wb, "Jam", $"Bulan {monthText} · jam dari paket yang dibeli bulan ini", printed, "#0891B2");
        Table(ws, HeadRow, 1, "TblJam", ["Keterangan", "Jam"],
            [["Terjual", new Hours(hours.SoldMinutes)], ["Terpakai", new Hours(hours.UsedMinutes)], ["Hangus", new Hours(hours.ExpiredMinutes)],
             ["Dibatalkan", new Hours(hours.VoidedMinutes)], ["Pindahan (Data Awal)", new Hours(hours.CarriedOverMinutes)]]);
        Fit(ws);

        // 6. Pergerakan kas: empty until Tarik / Tambah Kas (Alur 7).
        ws = NewSheet(wb, "Pergerakan Kas", $"Tanggal {dayText}", printed, "#64748B");
        var moves = daily.Moves ?? [];
        Table(ws, HeadRow, 1, "TblKas", ["Waktu", "No", "Jenis", "Jumlah", "Alasan", "Saksi", "Status"],
            [.. moves.Select(m => new object?[]
            {
                new Time(m.AtUtc), m.No, m.TypeName, new Money(m.Type == CashMovementType.Withdraw ? -m.Amount : m.Amount), m.ReasonText, m.Witness,
                m.Void is { } v ? $"Dibatalkan {Fmt.Time(v.AtUtc)} · {v.OperatorName} · {CashRules.Text(v.Reason, v.Note)}" : "Sah"
            })],
            totalLabel: "Total (yang sah)",
            formulas: moves.Count == 0 ? null : [(3, $"SUMIFS(D{HeadRow + 1}:D{HeadRow + moves.Count},G{HeadRow + 1}:G{HeadRow + moves.Count},\"Sah\")")],
            emptyNote: "Belum ada Tarik / Tambah Kas di tanggal ini.");
        for (var i = 0; i < moves.Count; i++)
            if (moves[i].Void is not null) ws.Range(HeadRow + 1 + i, 1, HeadRow + 1 + i, 7).Style.Font.SetStrikethrough().Font.SetFontColor(Gray);
        Fit(ws);

        // 8 (Alur 8). Laba F&B of the day: cost at the time of sale; stock adjustments below.
        var fnb = await FnbProfitAsync(day);
        ws = NewSheet(wb, "Laba F&B", $"Tanggal {dayText} · modal = harga modal saat jual · tanpa pesanan batal / tidak disajikan", printed, "#DB2777");
        Table(ws, HeadRow, 1, "TblLaba", ["Produk", "Terjual", "Penjualan", "Modal", "Laba kotor"],
            [.. fnb.PerProduct.Select(p => new object?[] { p.Name, p.Qty, new Money(p.Sales), new Money(p.Cost), new Money(p.Profit) })],
            sum: [1, 2, 3, 4], emptyNote: "Belum ada penjualan F&B di tanggal ini.");
        if (fnb.Adjustments.Count > 0)
        {
            var at = HeadRow + fnb.PerProduct.Count + (fnb.PerProduct.Count == 0 ? 3 : 3);
            Caption(ws, at, 1, "Penyesuaian stok");
            Table(ws, at + 1, 1, "TblPenyesuaian", ["Waktu", "Produk", "Jumlah", "Alasan", "Operator", "Nilai modal"],
                [.. fnb.Adjustments.Select(a => new object?[] { new Time(a.AtUtc), a.Product, a.Qty, a.Reason, a.Operator, new Money(a.CostValue) })],
                sum: [5]);
        }
        Fit(ws);

        // 7. Ringkasan bulanan: "Data lama" months (from Data Awal) in gray italic.
        ws = NewSheet(wb, "Ringkasan Bulanan", $"Tahun {day.Year}", printed, "#CA8A04");
        // LAINNYA only when used; "Data lama" = typed in Data Awal, "Sebagian" = go-live month (old days + app).
        var withOther = months.Any(m => m.Other != 0);
        string OldText(MonthRow m) => m.OldData ? "Data lama" : m.Partial ? $"Sebagian data lama ({Fmt.Rp(m.OldPart)})" : "";
        if (withOther)
            Table(ws, HeadRow, 1, "TblBulanan", ["Bulan", "Billing", "F&B", "Lainnya", "Total", "Data lama"],
                [.. months.Select(m => new object?[] { m.Label, new Money(m.Billing), new Money(m.Fnb), new Money(m.Other), new Money(m.Total), OldText(m) })],
                sum: [1, 2, 3, 4], emptyNote: "Belum ada pemasukan tahun ini.");
        else
            Table(ws, HeadRow, 1, "TblBulanan", ["Bulan", "Billing", "F&B", "Total", "Data lama"],
                [.. months.Select(m => new object?[] { m.Label, new Money(m.Billing), new Money(m.Fnb), new Money(m.Total), OldText(m) })],
                sum: [1, 2, 3], emptyNote: "Belum ada pemasukan tahun ini.");
        for (var i = 0; i < months.Count; i++)
            if (months[i].OldData || months[i].Partial) ws.Range(HeadRow + 1 + i, 1, HeadRow + 1 + i, withOther ? 6 : 5).Style.Font.SetItalic().Font.SetFontColor(Gray);
        Fit(ws);

        wb.Worksheet(1).SetTabActive();
        wb.FullCalculationOnLoad = true;
        wb.SaveAs(path);
        return path;
    }

    // ---- Excel look ----
    internal const int HeadRow = 4;   // title row 1, subtitle row 2, empty row 3, table header row 4
    private const string RpFormat = "\"Rp \"#,##0;[Red]-\"Rp \"#,##0";
    private const string DiffFormat = "\"Rp \"#,##0;-\"Rp \"#,##0;\"Pas\"";
    private const string DateTimeFormat = "[$-421]dd mmm yyyy hh:mm";   // 421 = Indonesian month names
    private static readonly XLColor Blue = XLColor.FromHtml("#1E3A8A"), Line = XLColor.FromHtml("#CBD5E1"),
        Gray = XLColor.FromHtml("#94A3B8"), Red = XLColor.FromHtml("#DC2626");
    private static readonly HashSet<string> WrapColumns = ["Keterangan", "Catatan", "Alasan"];

    private sealed record Money(long Value);
    private sealed record Diff(long Value);
    private sealed record Hours(long Minutes);
    private sealed record Time(DateTime Utc, string Format = "hh:mm");

    private static IXLWorksheet NewSheet(XLWorkbook wb, string name, string period, string printed, string tabColor)
    {
        var ws = wb.Worksheets.Add(name);
        ws.ShowGridLines = false;
        ws.SetTabColor(XLColor.FromHtml(tabColor));
        ws.Style.Font.FontName = "Calibri";
        ws.Cell(1, 1).Value = $"C3NeT Warnet — {name}";
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(Blue);
        ws.Cell(2, 1).Value = $"{period} · {printed}";
        ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.FromHtml("#64748B"));

        var page = ws.PageSetup;
        page.PageOrientation = XLPageOrientation.Landscape;
        page.FitToPages(1, 0);
        page.SetRowsToRepeatAtTop(HeadRow, HeadRow);
        page.Footer.Center.AddText("Halaman ");
        page.Footer.Center.AddText(XLHFPredefinedText.PageNumber);
        page.Footer.Center.AddText(" dari ");
        page.Footer.Center.AddText(XLHFPredefinedText.NumberOfPages);
        return ws;
    }

    private static void Caption(IXLWorksheet ws, int row, int col, string text)
    {
        ws.Cell(row, col).Value = text;
        ws.Cell(row, col).Style.Font.SetBold().Font.SetFontSize(12).Font.SetFontColor(Blue);
    }

    // A real Excel table: dark header, banded rows, filter, totals row (SUM) when asked.
    private static void Table(IXLWorksheet ws, int row, int col, string name, string[] header, IReadOnlyList<object?[]> rows,
        int[]? sum = null, string totalLabel = "Total", (int Field, string Formula)[]? formulas = null, string? emptyNote = null)
    {
        for (var c = 0; c < header.Length; c++) ws.Cell(row, col + c).Value = header[c];
        var head = ws.Range(row, col, row, col + header.Length - 1);
        if (row == HeadRow) ws.SheetView.FreezeRows(HeadRow);

        if (rows.Count == 0)
        {
            head.Style.Fill.SetBackgroundColor(Blue).Font.SetBold().Font.SetFontColor(XLColor.White);
            ws.Cell(row + 1, col).Value = emptyNote ?? "Belum ada data.";
            ws.Cell(row + 1, col).Style.Font.SetItalic().Font.SetFontColor(Gray);
            return;
        }

        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < rows[r].Length; c++) Put(ws.Cell(row + 1 + r, col + c), rows[r][c]);

        var table = ws.Range(row, col, row + rows.Count, col + header.Length - 1).CreateTable(name);
        table.Theme = XLTableTheme.TableStyleMedium2;
        table.ShowRowStripes = true;
        table.ShowAutoFilter = true;
        table.HeadersRow().Style.Fill.SetBackgroundColor(Blue).Font.SetBold().Font.SetFontColor(XLColor.White);

        if (sum is null && formulas is null) return;
        table.ShowTotalsRow = true;
        table.Field(0).TotalsRowLabel = totalLabel;
        foreach (var f in sum ?? []) table.Field(f).TotalsRowFunction = XLTotalsRowFunction.Sum;
        foreach (var (f, formula) in formulas ?? []) table.Field(f).TotalsRowFormulaA1 = formula;
        var totalRow = row + rows.Count + 1;
        foreach (var f in (sum ?? []).Concat((formulas ?? []).Select(x => x.Field)))
        {
            // Same number format as the column (first filled cell).
            var sample = Enumerable.Range(1, rows.Count).Select(i => ws.Cell(row + i, col + f)).FirstOrDefault(x => !x.IsEmpty());
            if (sample is not null) ws.Cell(totalRow, col + f).Style.NumberFormat.Format = sample.Style.NumberFormat.Format;
        }
        ws.Range(totalRow, col, totalRow, col + header.Length - 1).Style
            .Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#FEF3C7"))
            .Border.SetTopBorder(XLBorderStyleValues.Medium).Border.SetTopBorderColor(Blue);
    }

    private static void Put(IXLCell cell, object? v)
    {
        switch (v)
        {
            case null:
                cell.Value = Blank.Value;
                break;
            case Money m:
                cell.Value = m.Value;
                cell.Style.NumberFormat.Format = RpFormat;
                break;
            case Diff d:
                cell.Value = d.Value;
                cell.Style.NumberFormat.Format = DiffFormat;
                cell.Style.Font.SetBold().Font.SetFontColor(d.Value == 0 ? XLColor.FromHtml("#16A34A") : d.Value < 0 ? Red : XLColor.FromHtml("#EA580C"));
                break;
            case Hours h:
                cell.Value = Math.Round(h.Minutes / 60.0, 2);
                cell.Style.NumberFormat.Format = "0.0\" j\"";
                break;
            case Time t:
                cell.Value = Fmt.ToJakarta(t.Utc);
                cell.Style.NumberFormat.Format = t.Format;
                cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left);
                break;
            default:
                cell.Value = XLCellValue.FromObject(v);
                break;
        }
    }

    // Column widths from the table content (not the title), long text columns wrap.
    private static void Fit(IXLWorksheet ws)
    {
        var lastRow = ws.Tables.Any() ? ws.LastRowUsed()!.RowNumber() : HeadRow;   // empty sheet: ignore the note
        var lastCol = ws.Row(HeadRow).LastCellUsed()?.Address.ColumnNumber ?? 1;
        for (var c = 1; c <= lastCol; c++)
        {
            var column = ws.Column(c);
            if (WrapColumns.Contains(ws.Cell(HeadRow, c).GetString()))
            {
                column.Width = 40;
                ws.Range(HeadRow + 1, c, lastRow, c).Style.Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Top);
                continue;
            }
            column.AdjustToContents(HeadRow, lastRow);
            column.Width = Math.Clamp(column.Width + 3, 12, 45);
        }
    }
    private static async Task<HashSet<long>> VoidedIdsAsync(WarnetDbContext db, List<LedgerEntry> lines)
    {
        var ids = lines.Select(l => l.Id).ToList();
        return (await db.LedgerVoids.Where(v => ids.Contains(v.LedgerEntryId)).Select(v => v.LedgerEntryId).ToListAsync()).ToHashSet();
    }

    private static (DateTime From, DateTime To) MonthUtc(int year, int month)
    {
        var (from, _) = TransactionService.DayUtc(new DateOnly(year, month, 1));
        var (to, _) = TransactionService.DayUtc(new DateOnly(year, month, 1).AddMonths(1));
        return (from, to);
    }
}
