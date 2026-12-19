using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

public class SaleTests
{
    private const int Vip = 3, Regular = 1;

    [Fact]
    public async Task Cash_ticket_sale_makes_payment_ledger_ticket_and_batch()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();

        var result = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Vip, 6), cashReceived: 100_000);

        Assert.Equal(79_000, result.Payment.Amount);
        Assert.Equal(PaymentStatus.Paid, result.Payment.Status);
        Assert.NotNull(result.Ticket);
        Assert.Equal("6 Jam (5 Jam + 1 Jam)", result.Ticket.PackageText);

        using var db = t.Db();
        var ledger = await db.LedgerEntries.SingleAsync();
        Assert.Equal(LedgerSource.BillingCash, ledger.Source);
        Assert.Equal(79_000, ledger.Amount);
        Assert.Equal(op.Operator!.Id, ledger.OperatorId);
        Assert.Equal(op.Shift!.Id, ledger.ShiftId);

        var batch = await db.HourBatches.SingleAsync();
        Assert.Equal(360, batch.MinutesBalance);
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime.AddHours(24), batch.ExpiresAtUtc);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.Sale));
    }

    [Fact]
    public async Task Ticket_pin_is_stored_only_as_hash()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var result = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);

        using var db = t.Db();
        var ticket = await db.GuestTickets.SingleAsync();
        var pin = result.Ticket!.Pin;
        Assert.NotEqual(pin, ticket.PinHash);
        Assert.DoesNotContain(pin, ticket.PinHash);
        Assert.NotEqual(PasswordVerificationResult.Failed,
            new PasswordHasher<GuestTicket>().VerifyHashedPassword(ticket, ticket.PinHash, pin));
    }

    [Fact]
    public async Task Too_little_cash_is_rejected_and_nothing_saved()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Vip, 6), cashReceived: 50_000));

        using var db = t.Db();
        Assert.Equal(0, await db.Payments.CountAsync());
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Hundred_hours_rejected_for_guest()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 100), 600_000));
        Assert.Contains("khusus member", ex.Message);
    }

    [Fact]
    public async Task Sale_needs_open_shift()
    {
        using var t = new TestDb();
        var op = new OperatorSession(t.Time);
        op.SignIn((await t.Operators.LoginAsync("budi", "1234"))!, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000));
    }

    [Fact]
    public async Task Operator_started_session_shows_on_dashboard_and_ticks()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 7), 8_000);

        var card = (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 7);
        Assert.Equal(PcStatus.Dipakai, card.Status);
        Assert.Equal("Tamu", card.UserLabel);
        Assert.Equal(3600, card.SecondsLeft);

        t.Time.Advance(TimeSpan.FromSeconds(60));
        await t.Ticker.TickOnceAsync();
        card = (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 7);
        Assert.Equal(3540, card.SecondsLeft);
    }

    [Fact]
    public async Task Cannot_start_session_on_busy_pc_or_wrong_class()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 7), 8_000);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 7), 8_000));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Vip, 1, PcId: 8), 14_000));
    }

    [Fact]
    public async Task Tambah_paket_in_grace_resumes_session()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var first = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 3), 8_000);

        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();
        Assert.Equal(PcStatus.MasaTenggang, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);

        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.AddToSession, Regular, 1, SessionId: first.Payment.SessionId), 8_000);
        Assert.Equal(PcStatus.Dipakai, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);
    }

    [Fact]
    public async Task Grace_ends_after_30_seconds_unless_payment_dialog_open()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 3), 8_000);
        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();  // grace starts

        using (t.OpenPayments.Open(3))
        {
            t.Time.Advance(TimeSpan.FromSeconds(45));
            await t.Ticker.TickOnceAsync();
        }
        Assert.Equal(PcStatus.MasaTenggang, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);

        t.Time.Advance(TimeSpan.FromSeconds(30));
        await t.Ticker.TickOnceAsync();
        Assert.Equal(PcStatus.Kosong, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);
    }

    [Fact]
    public async Task LedgerEntry_cannot_be_updated_or_deleted()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);

        using (var db = t.Db())
        {
            var row = await db.LedgerEntries.FirstAsync();
            db.Entry(row).Property(l => l.Amount).CurrentValue = 1;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        using (var db = t.Db())
        {
            db.LedgerEntries.Remove(await db.LedgerEntries.FirstAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Reprint_is_counted_and_audited()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);

        await t.Sales.ReprintAsync(sale.Payment.TicketId!.Value, op.Operator!.Id);

        using var db = t.Db();
        Assert.Equal(1, (await db.GuestTickets.SingleAsync()).ReprintCount);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.TicketReprinted));
    }

    [Fact]
    public async Task Shift_sales_totals_cash()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Vip, 6), 79_000);

        var sales = await t.Sales.GetShiftSalesAsync(op.Shift!.Id);
        Assert.Equal(2, sales.Lines.Count);
        Assert.Equal(87_000, sales.CashTotal);
        Assert.Equal(0, sales.QrisTotal);
    }

    [Theory]
    [InlineData(58, 32)]
    [InlineData(80, 48)]
    public void Ticket_lines_fit_paper_width(int paperMm, int chars)
    {
        var doc = new TicketDocument("048213", "0715", "Premium", "12 Jam (10 Jam + 2 × 1 Jam)", 105_000,
            new DateTime(2026, 12, 23, 3, 0, 0, DateTimeKind.Utc), "Budi", new DateTime(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc));

        var lines = TicketLayout.Lines(doc, paperMm);
        Assert.All(lines, l => Assert.True(l.Length <= chars, $"'{l}' is longer than {chars}"));
        Assert.Contains(lines, l => l.Contains("048213"));
        Assert.Contains(lines, l => l.Contains("0715"));
        Assert.Contains(lines, l => l.Contains("23-12-2026 10:00"));
    }
}

public class PcFilterTests
{
    private static PcCard Card(int n, SeatClass k, PcStatus s) => new(n, n, 1, k.ToString(), k, s, null, 0, 0, null);

    private static readonly PcCard[] Cards =
    [
        Card(1, SeatClass.Regular, PcStatus.Kosong), Card(2, SeatClass.Regular, PcStatus.Dipakai),
        Card(21, SeatClass.Vip, PcStatus.Kosong), Card(22, SeatClass.Vip, PcStatus.Kosong),
    ];

    [Fact]
    public void Status_counts_respect_class_filter()
    {
        // KELAS = VIP: "Kosong" counts only VIP PCs.
        Assert.Equal(2, Cards.Count(c => PcFilter.Matches(c, PcStatus.Kosong, SeatClass.Vip, "")));
        Assert.Equal(3, Cards.Count(c => PcFilter.Matches(c, PcStatus.Kosong, null, "")));
    }

    [Fact]
    public void Class_counts_respect_status_filter()
    {
        Assert.Equal(1, Cards.Count(c => PcFilter.Matches(c, PcStatus.Dipakai, SeatClass.Regular, null)));
        Assert.Equal(0, Cards.Count(c => PcFilter.Matches(c, PcStatus.Dipakai, SeatClass.Vip, null)));
    }

    [Theory]
    [InlineData("21", 1)]
    [InlineData("02", 1)]
    [InlineData("2", 3)]   // 2, 21, 22
    [InlineData(" ", 4)]
    public void Search_by_pc_number(string search, int expected)
    {
        Assert.Equal(expected, Cards.Count(c => PcFilter.Matches(c, null, null, search)));
    }
}
