using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 7: Tarik / Tambah Kas + ganti PIN owner.
public class CashTests
{
    private const int Regular = 1;
    private const CashMovementType Tarik = CashMovementType.Withdraw, Tambah = CashMovementType.TopUp;

    // Budi: opening cash Rp100.000 + one cash ticket Rp8.000 = Rp108.000 expected in the drawer.
    private static async Task<OperatorSession> ShiftWith108kAsync(TestDb t)
    {
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        return op;
    }

    private static Task<CashMoveRow> MoveAsync(TestDb t, OperatorSession op, CashMovementType type, long amount, string? reason = null, string? note = null, string pin = TestDb.Pin) =>
        t.Cash.SaveAsync(op, type, amount, reason ?? CashRules.ReasonsFor(type)[0], note, pin, Guid.NewGuid());

    private static async Task<ShiftNumbers> NumbersAsync(TestDb t, OperatorSession op) => await t.Tx.NumbersAsync(op.Shift!.Id);

    [Fact]
    public async Task Tarik_and_Tambah_change_the_drawer_but_not_the_income()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);

        var tarik = await MoveAsync(t, op, Tarik, 50_000);
        await MoveAsync(t, op, Tambah, 20_000);

        var n = await NumbersAsync(t, op);
        Assert.Equal((78_000L, 8_000L, 20_000L, 50_000L, -30_000L), (n.Expected, n.Total, n.CashTopUp, n.CashWithdraw, n.CashMovements));
        Assert.Equal(("K001", "Tarik Kas", "Setor ke owner", "Budi"), (tarik.No, tarik.TypeName, tarik.Reason, tarik.Witness));
        Assert.Equal(8_000, (await new ReportService(t.Factory, t.Tx).DailyAsync(DateOnly.FromDateTime(Fmt.ToJakarta(t.Time.GetUtcNow().UtcDateTime)))).Total);
    }

    [Fact]
    public async Task Fields_are_checked_before_the_PIN()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);

        Assert.Equal("Isi jumlah uang (lebih dari Rp0).", (await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tarik, 0, pin: "000000"))).Message);
        Assert.Equal("Tulis catatan (minimal 3 huruf).", (await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tarik, 10_000, CashRules.Other, "x", "000000"))).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tambah, 10_000, "Setor ke bank"));   // not a Tambah reason
        using var db = t.Db();
        Assert.Equal(0, db.Shifts.Single().FailedPinAttempts);   // the wrong PIN was never checked
    }

    [Fact]
    public async Task Wrong_PIN_saves_nothing_and_is_counted()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        Assert.Equal("PIN owner salah.", (await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tarik, 10_000, pin: "111111"))).Message);
        using var db = t.Db();
        Assert.Equal(1, db.Shifts.Single().FailedPinAttempts);
        Assert.Empty(db.CashMoves);
    }

    [Fact]
    public async Task Tarik_more_than_the_drawer_is_refused_without_showing_the_amount_but_exactly_all_is_ok()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tarik, 108_001));
        Assert.Equal(CashRules.TooMuch, ex.Message);
        Assert.DoesNotContain("108", ex.Message);

        await MoveAsync(t, op, Tarik, 108_000);
        Assert.Equal(0, (await NumbersAsync(t, op)).Expected);
    }

    [Fact]
    public async Task A_double_click_saves_once_and_two_requests_never_go_below_zero()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        var id = Guid.NewGuid();

        var a = await t.Cash.SaveAsync(op, Tarik, 10_000, "Setor ke owner", null, TestDb.Pin, id);
        var b = await t.Cash.SaveAsync(op, Tarik, 10_000, "Setor ke owner", null, TestDb.Pin, id);
        Assert.Equal(a.Id, b.Id);

        // Rp98.000 left: two different Rp60.000 at the same time -> only one is saved.
        var tries = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            try { await MoveAsync(t, op, Tarik, 60_000); return true; }
            catch (InvalidOperationException) { return false; }
        })));
        Assert.Equal(1, tries.Count(ok => ok));
        Assert.Equal(38_000, (await NumbersAsync(t, op)).Expected);
    }

    [Fact]
    public async Task Void_needs_reason_and_PIN_and_keeps_the_line()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        var row = await MoveAsync(t, op, Tarik, 50_000);

        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Cash.VoidAsync(op, row.Id, null, null, TestDb.Pin));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Cash.VoidAsync(op, row.Id, "Salah jumlah", null, "111111"));
        var voided = await t.Cash.VoidAsync(op, row.Id, "Salah jumlah", null, TestDb.Pin);

        Assert.Equal("Salah jumlah", voided.Void!.Reason);
        Assert.Equal(108_000, (await NumbersAsync(t, op)).Expected);
        Assert.Single(await t.Cash.ListAsync(op.Shift!.Id));
        Assert.Equal("Sudah dibatalkan.", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Cash.VoidAsync(op, row.Id, "Tidak jadi", null, TestDb.Pin))).Message);
    }

    [Fact]
    public async Task Void_of_Tambah_is_refused_when_the_drawer_would_go_below_zero()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        var tambah = await MoveAsync(t, op, Tambah, 50_000);
        await MoveAsync(t, op, Tarik, 158_000);   // drawer: 0

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Cash.VoidAsync(op, tambah.Id, "Tidak jadi", null, TestDb.Pin));
        Assert.Contains("minus", ex.Message);
    }

    [Fact]
    public async Task After_the_count_is_locked_no_new_movement_and_no_void()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        var row = await MoveAsync(t, op, Tarik, 50_000);

        await t.ShiftClose.LockCountAsync(op, 58_000);

        await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tambah, 10_000));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Cash.VoidAsync(op, row.Id, "Tidak jadi", null, TestDb.Pin));
        Assert.Equal(58_000, await t.ShiftClose.LockedCountAsync(op.Shift!.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.ShiftClose.CloseAsync(op, 60_000, "beda"));   // must match the locked amount
        var report = await t.ShiftClose.CloseAsync(op, 58_000, null);
        Assert.Equal(0, report.Difference);
    }

    [Fact]
    public async Task Shift_report_shows_both_lines_the_list_with_voids_and_the_PIN_warning()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        await MoveAsync(t, op, Tambah, 20_000);
        var tarik = await MoveAsync(t, op, Tarik, 50_000);
        await t.Cash.VoidAsync(op, tarik.Id, "Salah jumlah", null, TestDb.Pin);
        for (var i = 0; i < 5; i++) await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(t, op, Tarik, 1_000, pin: "000000"));

        var report = await t.ShiftClose.CloseAsync(op, 128_000, null);
        var lines = string.Join("\n", ShiftCloseService.ReportLines(report));

        Assert.Contains("+ Tambah Kas", lines);
        Assert.Contains("-Rp0", lines);   // Tarik Kas after the void
        Assert.Contains("PERGERAKAN KAS", lines);
        Assert.Contains("K002", lines);
        Assert.Contains("BATAL", lines);
        Assert.Contains("Ada 5 percobaan PIN owner yang salah", lines.Replace("\n", " "));
    }

    [Fact]
    public async Task Reports_and_Excel_show_the_cash_movements()
    {
        using var t = new TestDb();
        var op = await ShiftWith108kAsync(t);
        await MoveAsync(t, op, Tarik, 50_000);
        var reports = new ReportService(t.Factory, t.Tx);
        var day = DateOnly.FromDateTime(Fmt.ToJakarta(t.Time.GetUtcNow().UtcDateTime));

        Assert.Single((await reports.DailyAsync(day)).Moves!);
        var shift = (await reports.ShiftsAsync(day)).Single();
        Assert.Equal((0L, 50_000L, 8_000L), (shift.TopUp, shift.Withdraw, shift.Income));

        var folder = Path.Combine(Path.GetTempPath(), "warnet-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var wb = new XLWorkbook(await reports.ExportExcelAsync(day, folder));
            var ws = wb.Worksheet("Pergerakan Kas");
            Assert.Equal("K001", ws.Cell(5, 2).GetString());
            Assert.Equal(-50_000, ws.Cell(5, 4).GetValue<long>());
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Owner_PIN_change_rules()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        async Task<string> Fail(string old, string nw, string rep) =>
            (await Assert.ThrowsAsync<InvalidOperationException>(() => t.OwnerPin.ChangeAsync(op, old, nw, rep))).Message;

        Assert.Equal("PIN baru harus 6 angka.", await Fail(TestDb.Pin, "12345", "12345"));
        Assert.Equal("Ulangi PIN baru tidak sama.", await Fail(TestDb.Pin, "482915", "482916"));
        Assert.Equal("PIN baru harus beda dari PIN lama.", await Fail(TestDb.Pin, TestDb.Pin, TestDb.Pin));
        Assert.Contains("terlalu mudah", await Fail(TestDb.Pin, "777777", "777777"));
        Assert.Contains("terlalu mudah", await Fail("482915", "654321", "654321"));
        Assert.Equal("PIN lama salah.", await Fail("000000", "482915", "482915"));
        using (var db = t.Db()) Assert.Equal(1, db.Shifts.Single().FailedPinAttempts);

        await t.OwnerPin.ChangeAsync(op, TestDb.Pin, "482915", "482915");
        Assert.False(await t.OwnerPin.VerifyAsync(op, TestDb.Pin, "tes"));
        Assert.True(await t.OwnerPin.VerifyAsync(op, "482915", "tes"));

        OwnerPinService.AddDevPin(t.Factory);   // app restart (Debug seed) must not put 123456 back
        Assert.True(await t.OwnerPin.VerifyAsync(op, "482915", "tes"));
        using var db2 = t.Db();
        Assert.Single(db2.AuditLogs.Where(a => a.Action == AuditActions.OwnerPinChanged));
        Assert.DoesNotContain(db2.AuditLogs.ToList(), a => (a.Detail ?? "").Contains("482915"));
    }
}
