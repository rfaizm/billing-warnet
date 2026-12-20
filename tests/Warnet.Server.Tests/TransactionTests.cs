using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class TransactionTests
{
    private const int Regular = 1, Pc03 = 3;

    private static async Task<long> LastLineIdAsync(TestDb t)
    {
        using var db = t.Db();
        return await db.LedgerEntries.MaxAsync(l => l.Id);
    }

    // ---------- void ----------

    [Fact]
    public async Task Unused_cash_ticket_can_be_voided_and_cannot_be_used_any_more()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 2), 16_000);
        var id = await LastLineIdAsync(t);

        var preview = await t.Tx.PreviewVoidAsync(id);
        Assert.True(preview.Allowed);
        Assert.Contains(preview.Effects, e => e.Contains("tidak bisa dipakai lagi"));

        await t.Tx.VoidAsync(op, id, VoidReasons.WrongPackage, null, TestDb.Pin);

        Assert.Equal("Tiket ini sudah dibatalkan kasir.", (await t.Agents.LoginTicketAsync(Pc03, sale.Ticket!.Code, sale.Ticket.Pin)).Error);
        var n = await t.Tx.NumbersAsync(op.Shift!.Id);
        Assert.Equal((0L, 1, 1, 100_000L), (n.Total, n.Count, n.VoidedCount, n.Expected)); // opening 100.000, nothing else
        var row = (await t.Tx.ListAsync(op.Shift.Id)).Single();
        Assert.Equal(VoidReasons.WrongPackage, row.Void!.Reason);              // the line stays, marked cancelled
        using var db = t.Db();
        Assert.Equal(0, (await db.HourBatches.SingleAsync()).MinutesBalance);
    }

    [Fact]
    public async Task Ticket_in_use_cannot_be_voided()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 2), 16_000);
        await t.Agents.LoginTicketAsync(Pc03, sale.Ticket!.Code, sale.Ticket.Pin);

        var preview = await t.Tx.PreviewVoidAsync(await LastLineIdAsync(t));
        Assert.Equal($"Tiket {sale.Ticket.Code} sedang dipakai di PC 03.", preview.Refused);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Tx.VoidAsync(op, preview.Row.Id, VoidReasons.WrongPackage, null, TestDb.Pin));
    }

    [Fact]
    public async Task Partly_used_ticket_cannot_be_voided()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 10), 65_000);
        await t.Agents.LoginTicketAsync(Pc03, sale.Ticket!.Code, sale.Ticket.Pin);
        for (var i = 0; i < 3; i++) { t.Time.Advance(TimeSpan.FromMinutes(1)); await t.Ticker.TickOnceAsync(); }
        await t.Agents.LogoutAsync(Pc03);

        var preview = await t.Tx.PreviewVoidAsync(await LastLineIdAsync(t));
        Assert.Equal($"Tiket {sale.Ticket.Code} sudah dipakai, sisa 9 j 57 m dari 10 j 00 m.", preview.Refused);
    }

    [Fact]
    public async Task Qris_void_adds_cash_refund_line_that_is_not_income()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var member = t.AddMember("nanda", "1234");
        var p = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.MemberBuy, Regular, 5, MemberId: member));
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");
        var id = await LastLineIdAsync(t);

        await t.Tx.VoidAsync(op, id, VoidReasons.CustomerCancelled, null, TestDb.Pin);

        var rows = await t.Tx.ListAsync(op.Shift!.Id);
        var refund = rows.First();                                              // newest first
        Assert.True(refund.IsRefund);
        Assert.Equal($"Uang kembali T{id:000} (batal QRIS)", refund.Description);
        var n = await t.Tx.NumbersAsync(op.Shift.Id);
        Assert.Equal((0L, 0L, 35_000L, 100_000L - 35_000L), (n.BillingQris, n.CashIn, n.CashOut, n.Expected));
        Assert.Equal(0, (await t.Members.ListAsync()).Single().MinutesByClass[SeatClass.Regular]);

        Assert.Equal("Baris uang kembali tidak bisa dibatalkan.", (await t.Tx.PreviewVoidAsync(refund.Id)).Refused);
    }

    [Fact]
    public async Task Operator_started_session_void_removes_the_hours_within_the_first_minute()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc03), 8_000);
        t.Time.Advance(TimeSpan.FromSeconds(40));
        await t.Ticker.TickOnceAsync();

        await t.Tx.VoidAsync(op, await LastLineIdAsync(t), VoidReasons.WrongClass, null, TestDb.Pin);
        t.Time.Advance(TimeSpan.FromSeconds(1));                               // the ticker runs every second
        await t.Ticker.TickOnceAsync();
        Assert.Equal(PcScreen.Grace, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Theory]
    [InlineData(null, null, "Pilih alasan")]
    [InlineData(VoidReasons.Other, "ab", "minimal 3 huruf")]
    public async Task Void_needs_a_reason(string? reason, string? note, string error)
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Tx.VoidAsync(op, 1, reason!, note, TestDb.Pin));
        Assert.Contains(error, ex.Message);
    }

    [Fact]
    public async Task Wrong_pin_is_audited_counted_and_nothing_is_voided()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Tx.VoidAsync(op, 1, VoidReasons.WrongPackage, null, "000000"));
        Assert.Equal("PIN owner salah.", ex.Message);

        using var db = t.Db();
        var audit = await db.AuditLogs.SingleAsync(a => a.Action == AuditActions.OwnerPinFailed);
        Assert.DoesNotContain("000000", audit.Detail);
        Assert.Equal(1, (await db.Shifts.SingleAsync()).FailedPinAttempts);
        Assert.Equal(0, await db.LedgerVoids.CountAsync());
        Assert.Equal(1, (await t.ShiftClose.WarningsAsync(op.Shift!.Id)).WrongOwnerPins);
    }

    [Fact]
    public async Task Lines_of_a_closed_shift_cannot_be_voided()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        await t.ShiftClose.CloseAsync(op, 108_000, null);

        Assert.Equal("Shift sudah ditutup.", (await t.Tx.PreviewVoidAsync(1)).Refused);
    }

    // ---------- shift numbers + close ----------

    [Fact]
    public async Task Shift_numbers_and_expected_cash()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();                                    // opening 100.000
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 5), 35_000);
        var q = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 10));
        await t.Sales.SimulateQrisPaidAsync(q.Id, "");

        var n = await t.Tx.NumbersAsync(op.Shift!.Id);
        Assert.Equal((43_000L, 65_000L, 108_000L, 3, 143_000L), (n.BillingCash, n.BillingQris, n.Total, n.Count, n.Expected));
    }

    [Fact]
    public async Task Close_is_blocked_while_a_cash_order_waits()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        await t.Agents.LoginTicketAsync(Pc03, sale.Ticket!.Code, sale.Ticket.Pin);
        await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(1, PayMethod.Cash));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.ShiftClose.CloseAsync(op, 108_000, null));
        Assert.Equal("Masih ada 1 pesanan tunai yang menunggu. Terima atau tolak dulu.", ex.Message);
    }

    [Fact]
    public async Task Difference_needs_a_note_then_closes_and_next_opening_uses_counted()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000); // expected 108.000

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.ShiftClose.CloseAsync(op, 101_000, null));
        Assert.Contains("Tulis catatan", ex.Message);

        var report = await t.ShiftClose.CloseAsync(op, 101_000, "uang kembalian salah");
        Assert.Equal((108_000L, -7_000L), (report.Numbers.Expected, report.Difference));
        Assert.Equal(101_000, (await t.Shifts.GetOpeningSuggestionAsync()).Amount);
        Assert.All(ShiftCloseService.ReportLines(report), l => Assert.True(l.Length <= 32, l));
        Assert.Contains(ShiftCloseService.ReportLines(report), l => l.Contains("KURANG Rp7.000"));
    }

    [Fact]
    public async Task Exact_count_closes_without_note()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var report = await t.ShiftClose.CloseAsync(op, 100_000, null);
        Assert.Equal(0, report.Difference);
    }

    // ---------- owner gate ----------

    [Fact]
    public void Owner_gate_opens_one_page_for_5_minutes()
    {
        using var t = new TestDb();
        t.Gate.Open("laporan");
        Assert.True(t.Gate.IsOpen("laporan"));
        Assert.False(t.Gate.IsOpen("pengaturan"));

        t.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.True(t.Gate.IsOpen("laporan"));
        t.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(t.Gate.IsOpen("laporan"));
    }

    [Fact]
    public void Owner_gate_lock_closes_it()
    {
        using var t = new TestDb();
        t.Gate.Open("laporan");
        t.Gate.Lock();
        Assert.Null(t.Gate.OpenArea);
    }

    [Fact]
    public async Task Owner_pin_ok_is_audited_without_the_pin()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        Assert.True(await t.OwnerPin.VerifyAsync(op, TestDb.Pin, "buka Laporan"));
        using var db = t.Db();
        var a = await db.AuditLogs.SingleAsync(x => x.Action == AuditActions.OwnerPinOk);
        Assert.Equal("buka Laporan", a.Detail);
    }
}
