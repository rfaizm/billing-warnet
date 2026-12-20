using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record DailyReport(
    DateOnly Day, long Total, long Billing, long Fnb, int Count, int Voided, long CashDifference,
    IReadOnlyDictionary<string, long> PerSource, IReadOnlyDictionary<string, long> PerOperator);

public sealed record ShiftRow(
    string OperatorName, DateTime OpenedAtUtc, DateTime? ClosedAtUtc, long Income, long Expected,
    long? Counted, long? Difference, string? Note);

public sealed record MonthRow(int Year, int Month, long Billing, long Fnb, bool OldData)
{
    public long Total => Billing + Fnb;
    public string Label => new DateTime(Year, Month, 1).ToString("MMM yyyy", Fmt.Id);
}

public sealed record PackageRow(string Package, int Count, long Income);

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
        var income = lines.Where(l => !l.IsRefund && !voided.Contains(l.Id)).ToList();
        var names = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var difference = await db.Shifts.Where(s => s.ClosedAtUtc >= from && s.ClosedAtUtc < to).SumAsync(s => s.Difference ?? 0);

        return new DailyReport(day, income.Sum(l => l.Amount), income.Where(l => l.IsBilling).Sum(l => l.Amount),
            income.Where(l => !l.IsBilling).Sum(l => l.Amount), lines.Count(l => !l.IsRefund), voided.Count, difference,
            income.GroupBy(l => TransactionService.SourceText(l.Source)).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount)),
            income.GroupBy(l => names.GetValueOrDefault(l.OperatorId, "?")).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount)));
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
                s.ExpectedCash ?? n.Expected, s.CountedCash, s.Difference, s.CloseNote));
        }
        return rows;
    }

    // Income per month of a year (system data; old manual months come with Data Awal, Alur 12).
    public async Task<IReadOnlyList<MonthRow>> MonthsAsync(int year)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, _) = TransactionService.DayUtc(new DateOnly(year, 1, 1));
        var (to, _) = TransactionService.DayUtc(new DateOnly(year + 1, 1, 1));
        var lines = await db.LedgerEntries.Where(l => l.AtUtc >= from && l.AtUtc < to && l.Source != LedgerSource.CashRefund).ToListAsync();
        var voided = await VoidedIdsAsync(db, lines);
        return lines.Where(l => !voided.Contains(l.Id))
            .GroupBy(l => Fmt.ToJakarta(l.AtUtc).Month)
            .OrderBy(g => g.Key)
            .Select(g => new MonthRow(year, g.Key, g.Where(l => l.IsBilling).Sum(l => l.Amount), g.Where(l => !l.IsBilling).Sum(l => l.Amount), false))
            .ToList();
    }

    // Count + income per package sold in a month.
    public async Task<IReadOnlyList<PackageRow>> PackagesAsync(int year, int month)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, to) = MonthUtc(year, month);
        var lines = await db.LedgerEntries.Where(l => l.AtUtc >= from && l.AtUtc < to && l.Source != LedgerSource.CashRefund).ToListAsync();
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
        return new HoursRow(sold, sold - left - expired - voided, expired, voided, 0);
    }

    // Excel for the owner: Documents\C3NeT\Laporan-yyyy-mm-dd.xlsx (or another folder). Returns the file path.
    public async Task<string> ExportExcelAsync(DateOnly day, string? folder = null)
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

        using var wb = new XLWorkbook();
        Sheet(wb, "Ringkasan", ["Keterangan", "Nilai"],
            [["Tanggal", day.ToString("dd-MM-yyyy")], ["Total pemasukan", daily.Total], ["Billing", daily.Billing], ["F&B", daily.Fnb],
             ["Transaksi", daily.Count], ["Dibatalkan", daily.Voided], ["Selisih kas (shift ditutup)", daily.CashDifference],
             .. daily.PerSource.Select(kv => new object[] { kv.Key, kv.Value }),
             .. daily.PerOperator.Select(kv => new object[] { $"Operator {kv.Key}", kv.Value })]);
        Sheet(wb, "Transaksi", ["Jam", "No", "Keterangan", "Sumber", "Operator", "Jumlah", "Dibatalkan"],
            lines.Reverse().Select(r => new object[] { Fmt.Time(r.AtUtc), r.No, r.Description, r.SourceText, r.OperatorName,
                r.IsRefund ? -r.Amount : r.Amount, r.Void is { } v ? $"{Fmt.Time(v.AtUtc)} {v.OperatorName}: {v.Reason}" : "" }));
        Sheet(wb, "Per Shift", ["Operator", "Buka", "Tutup", "Pendapatan", "Kas seharusnya", "Dihitung", "Selisih", "Catatan"],
            shifts.Select(s => new object[] { s.OperatorName, Fmt.Time(s.OpenedAtUtc), s.ClosedAtUtc is { } c ? Fmt.Time(c) : "Masih buka",
                s.Income, s.Expected, (object?)s.Counted ?? "", (object?)s.Difference ?? "", s.Note ?? "" }));
        Sheet(wb, "Per Paket", ["Paket", "Jumlah", "Pemasukan"], packages.Select(p => new object[] { p.Package, p.Count, p.Income }));
        Sheet(wb, "Jam", ["Keterangan", "Jam"],
            [["Terjual", hours.SoldMinutes / 60.0], ["Terpakai", hours.UsedMinutes / 60.0], ["Hangus", hours.ExpiredMinutes / 60.0],
             ["Dibatalkan", hours.VoidedMinutes / 60.0], ["Pindahan (Data Awal)", hours.CarriedOverMinutes / 60.0]]);
        Sheet(wb, "Pergerakan Kas", ["Jam", "Jenis", "Jumlah", "Alasan", "Saksi"], []); // Tarik / Tambah Kas: Alur 7
        Sheet(wb, "Ringkasan Bulanan", ["Bulan", "Billing", "F&B", "Total", "Data lama"],
            months.Select(m => new object[] { m.Label, m.Billing, m.Fnb, m.Total, m.OldData ? "ya" : "" }));
        wb.SaveAs(path);
        return path;
    }

    private static void Sheet(XLWorkbook wb, string name, string[] header, IEnumerable<object[]> rows)
    {
        var ws = wb.Worksheets.Add(name);
        for (var c = 0; c < header.Length; c++) ws.Cell(1, c + 1).Value = header[c];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++) ws.Cell(r, c + 1).Value = XLCellValue.FromObject(row[c]);
            r++;
        }
        ws.Columns().AdjustToContents();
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
