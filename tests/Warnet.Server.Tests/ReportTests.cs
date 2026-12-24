using ClosedXML.Excel;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class ReportTests
{
    private const int Regular = 1;
    private static readonly DateOnly Day = new(2026, 12, 21); // TestDb clock: 21 Dec 2026 10:00 WIB

    private static async Task<(OperatorSession Op, ReportService Reports)> SalesDayAsync(TestDb t)
    {
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);         // T001 cash
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 5), 35_000);        // T002 cash
        var q = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 10));
        await t.Sales.SimulateQrisPaidAsync(q.Id, "");                                                     // T003 QRIS 65.000
        await t.Tx.VoidAsync(op, 1, VoidReasons.WrongPackage, null, TestDb.Pin);                           // T001 cancelled
        return (op, new ReportService(t.Factory, t.Tx));
    }

    [Fact]
    public async Task Daily_report_leaves_out_cancelled_lines()
    {
        using var t = new TestDb();
        var (_, reports) = await SalesDayAsync(t);

        var d = await reports.DailyAsync(Day);
        Assert.Equal((100_000L, 100_000L, 0L, 3, 1), (d.Total, d.Billing, d.Fnb, d.Count, d.Voided));
        Assert.Equal(35_000, d.PerSource["Billing – Tunai"]);
        Assert.Equal(65_000, d.PerSource["Billing – QRIS"]);
        Assert.Equal(100_000, d.PerOperator["Budi"]);
    }

    [Fact]
    public async Task Per_shift_shows_open_then_closed_with_difference()
    {
        using var t = new TestDb();
        var (op, reports) = await SalesDayAsync(t);
        Assert.Null((await reports.ShiftsAsync(Day)).Single().ClosedAtUtc);       // "Masih buka"

        await t.ShiftClose.CloseAsync(op, 130_000, "kurang 5 ribu");               // expected 100.000 + 35.000
        var row = (await reports.ShiftsAsync(Day)).Single();
        Assert.Equal((100_000L, 135_000L, 130_000L, -5_000L), (row.Income, row.Expected, row.Counted!.Value, row.Difference!.Value));
        Assert.Equal(-5_000, (await reports.DailyAsync(Day)).CashDifference);
    }

    [Fact]
    public async Task Monthly_packages_and_hours()
    {
        using var t = new TestDb();
        var (_, reports) = await SalesDayAsync(t);

        var month = (await reports.MonthsAsync(2026)).Single();
        Assert.Equal((12, 100_000L), (month.Month, month.Total));

        var packages = await reports.PackagesAsync(2026, 12);
        Assert.Equal(2, packages.Count);                                           // the cancelled 1 h is not counted
        Assert.Equal(65_000, packages.Single(p => p.Package == "Regular 10 Jam").Income);

        var hours = await reports.HoursAsync(2026, 12);
        Assert.Equal((16 * 60L, 0L, 60L), (hours.SoldMinutes, hours.UsedMinutes, hours.VoidedMinutes));
    }

    [Fact]
    public async Task Excel_file_has_all_sheets()
    {
        using var t = new TestDb();
        var (_, reports) = await SalesDayAsync(t);
        var folder = Path.Combine(Path.GetTempPath(), "warnet-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = await reports.ExportExcelAsync(Day, folder);
            Assert.EndsWith("Laporan-2026-12-21.xlsx", path);

            using var wb = new XLWorkbook(path);
            Assert.Equal(
                ["Ringkasan", "Transaksi", "Per Shift", "Per Paket", "Jam", "Pergerakan Kas", "Laba F&B", "Ringkasan Bulanan"],
                wb.Worksheets.Select(w => w.Name));
            Assert.True(wb.Worksheet("Ringkasan").TabActive);
            Assert.Equal(100_000, wb.Worksheet("Ringkasan").Cell(5, 1).GetValue<long>());   // "Total pendapatan" card

            var tx = wb.Worksheet("Transaksi");
            Assert.Equal("T001", tx.Cell(5, 2).GetString());                        // header on row 4, oldest first
            Assert.Equal(XLDataType.Number, tx.Cell(5, 6).DataType);                // money is a real number
            Assert.Equal("Dibatalkan", tx.Cell(5, 7).GetString());
            Assert.True(tx.Cell(5, 3).Style.Font.Strikethrough);                    // T001 is cancelled
            Assert.False(tx.Cell(6, 3).Style.Font.Strikethrough);
            Assert.Contains("SUMIFS", tx.Cell(8, 6).FormulaA1);                     // totals row after 3 lines
            Assert.Single(tx.Tables);

            Assert.Contains("Belum ada Tarik / Tambah Kas", wb.Worksheet("Pergerakan Kas").Cell(5, 1).GetString());   // Alur 7: empty day
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}

public class ReportLineTests
{
    [Fact]
    public void Shift_report_note_wraps_at_spaces()
    {
        var n = new ShiftNumbers(200_000, 8_000, 0, 0, 0, 8_000, 3, 2, 8_000, 8_000, 0, 200_000);
        var r = new ShiftReport("Budi", DateTime.UtcNow, DateTime.UtcNow, n, 230_000, 30_000, "uang lebih dari kembalian kemarin", 0, 0);
        var lines = ShiftCloseService.ReportLines(r);
        Assert.Contains("uang lebih dari kembalian", lines);
        Assert.Contains("kemarin", lines);
        Assert.All(lines, l => Assert.True(l.Length <= 32));
    }
}
