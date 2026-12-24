using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class AgentTests
{
    private const int Regular = 1;
    private const int Pc03 = 3, Pc04 = 4, Pc15Premium = 15;

    private static async Task<(OperatorSession Op, string Code, string Pin)> SellTicketAsync(TestDb t, int hours = 1, int cls = Regular)
    {
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, cls, hours), 1_000_000);
        return (op, sale.Ticket!.Code, sale.Ticket.Pin);
    }

    [Fact]
    public void Pc_offline_after_15_seconds_without_heartbeat()
    {
        using var t = new TestDb();
        var monitor = new HeartbeatMonitor(t.Time);
        monitor.Beat(Pc03);

        t.Time.Advance(TimeSpan.FromSeconds(14));
        Assert.True(monitor.IsOnline(Pc03));
        t.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(monitor.IsOnline(Pc03));
        Assert.False(monitor.IsOnline(Pc04)); // never sent a heartbeat
    }

    [Fact]
    public async Task Offline_pc_shows_offline_and_a_session_sold_there_waits()   // Alur 6d: was "cannot start"
    {
        using var t = new TestDb();
        var monitor = new HeartbeatMonitor(t.Time); // nobody online
        var dashboard = new DashboardService(t.Factory, t.Time, monitor);
        var sales = new SaleService(t.Factory, t.Time, new(new HttpClient(t.Midtrans), new(TestDb.FakeServerKey)), new WriteLock(), monitor);
        var op = await t.BudiOnShiftAsync();

        Assert.Equal(PcStatus.Offline, (await dashboard.GetCardsAsync()).Single(c => c.Number == 7).Status);
        await sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: 7), 8_000);
        using var db = t.Db();
        Assert.True(db.Sessions.Single(s => s.PcId == 7).IsWaiting);   // the time starts when PC 07 connects
    }

    [Fact]
    public async Task Ticket_login_ok_then_dashboard_shows_ticket_code()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);

        var result = await t.Agents.LoginTicketAsync(Pc03, code, pin);

        Assert.True(result.Ok, result.Error);
        var state = await t.Agents.GetStateAsync(Pc03);
        Assert.Equal(PcScreen.Playing, state.Screen);
        Assert.Equal(3600, state.SecondsLeft);
        Assert.Equal(code, state.TicketCode);
        Assert.Equal($"Tiket {code}", (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).UserLabel);
    }

    [Fact]
    public async Task Wrong_pin_counts_and_5_wrong_gives_60_seconds_cooldown()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        var wrong = pin == "0000" ? "1111" : "0000";

        Assert.Equal("Kode atau PIN salah (1/5).", (await t.Agents.LoginTicketAsync(Pc03, code, wrong)).Error);
        Assert.Equal("Kode atau PIN salah (2/5).", (await t.Agents.LoginTicketAsync(Pc03, "999999", pin)).Error);
        for (var i = 0; i < 3; i++) await t.Agents.LoginTicketAsync(Pc03, code, wrong);

        var blocked = await t.Agents.LoginTicketAsync(Pc03, code, pin); // right PIN, but waiting
        Assert.Contains("Coba lagi dalam 60 detik", blocked.Error);
        Assert.True((await t.Agents.LoginTicketAsync(Pc04, code, pin)).Ok); // other PC is not blocked
    }

    [Fact]
    public async Task Cooldown_ends_after_60_seconds()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        for (var i = 0; i < 5; i++) await t.Agents.LoginTicketAsync(Pc03, code, "x");

        t.Time.Advance(TimeSpan.FromSeconds(60));
        Assert.True((await t.Agents.LoginTicketAsync(Pc03, code, pin)).Ok);
    }

    [Fact]
    public async Task Expired_ticket_is_rejected()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t, hours: 5);
        t.Time.Advance(TimeSpan.FromHours(25));

        Assert.StartsWith("Tiket sudah hangus (berlaku s/d", (await t.Agents.LoginTicketAsync(Pc03, code, pin)).Error);
    }

    [Fact]
    public async Task Ticket_of_other_class_is_rejected()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);

        Assert.Equal("Tiket ini untuk kelas Regular. PC ini kelas Premium.",
            (await t.Agents.LoginTicketAsync(Pc15Premium, code, pin)).Error);
    }

    [Fact]
    public async Task Ticket_in_use_on_other_pc_is_rejected()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);

        Assert.Equal("Tiket sedang dipakai di PC 03.", (await t.Agents.LoginTicketAsync(Pc04, code, pin)).Error);
    }

    [Fact]
    public async Task Ticket_with_no_hours_left_is_rejected()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();      // grace
        t.Time.Advance(TimeSpan.FromSeconds(30));
        await t.Ticker.TickOnceAsync();      // ended

        Assert.Equal("Waktu tiket habis. Beli paket di operator.", (await t.Agents.LoginTicketAsync(Pc03, code, pin)).Error);
    }

    [Fact]
    public async Task Logout_keeps_ticket_hours_and_login_again_works()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t, hours: 2);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        t.Time.Advance(TimeSpan.FromMinutes(30));
        await t.Ticker.TickOnceAsync();

        await t.Agents.LogoutAsync(Pc03);
        Assert.Equal(PcScreen.Locked, (await t.Agents.GetStateAsync(Pc03)).Screen);

        Assert.True((await t.Agents.LoginTicketAsync(Pc04, code, pin)).Ok);
        Assert.Equal(90 * 60, (await t.Agents.GetStateAsync(Pc04)).SecondsLeft);
    }

    [Fact]
    public async Task Logout_of_operator_started_session_loses_hours()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 2, PcId: Pc03), 16_000);

        await t.Agents.LogoutAsync(Pc03);

        using var db = t.Db();
        Assert.Equal(0, (await db.HourBatches.SingleAsync()).MinutesBalance);
    }

    [Fact]
    public async Task Pc_qris_top_up_adds_new_batch_on_same_ticket_with_own_validity()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t, hours: 1);       // ends 23:59 today
        await t.Agents.LoginTicketAsync(Pc03, code, pin);

        var buy = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(5, PayMethod.Qris));
        Assert.True(buy.Ok, buy.Error);
        Assert.NotNull(buy.Qris);
        await t.Sales.SimulateQrisPaidAsync(buy.Qris.PaymentId, "");

        using var db = t.Db();
        var ticket = await db.GuestTickets.SingleAsync();
        var batches = await db.HourBatches.Where(b => b.TicketId == ticket.Id).OrderBy(b => b.Id).ToListAsync();
        Assert.Equal(2, batches.Count);
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime.AddHours(24), batches[1].ExpiresAtUtc); // 5h: +24h
        Assert.Equal(batches[1].ExpiresAtUtc, ticket.ValidUntilUtc);
        Assert.Equal(6 * 3600, (await t.Agents.GetStateAsync(Pc03)).SecondsLeft);
        Assert.Equal(LedgerSource.BillingQris, (await db.LedgerEntries.OrderBy(l => l.Id).LastAsync()).Source);
    }

    [Fact]
    public async Task Hundred_hours_rejected_from_pc()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);

        var buy = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(100, PayMethod.Cash));
        Assert.False(buy.Ok);
        Assert.Contains("khusus member", buy.Error);
    }

    [Fact]
    public async Task Cash_order_has_4_digit_code_and_same_order_returned_twice()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);

        var first = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(6, PayMethod.Cash));
        var second = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(6, PayMethod.Cash));

        Assert.Matches("^[0-9]{4}$", first.Order!.Code);
        Assert.Equal(43_000, first.Order.Amount);
        Assert.Equal(first.Order.Code, second.Order!.Code);
        Assert.Single(await t.Orders.ListOpenAsync());
    }

    [Fact]
    public async Task Cash_order_expires_after_15_minutes_without_income()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(1, PayMethod.Cash));
        var closed = new List<int>();
        t.Orders.Closed += (pcId, _) => closed.Add(pcId);

        t.Time.Advance(TimeSpan.FromMinutes(14));
        await t.Orders.ExpireDueAsync();
        Assert.Single(await t.Orders.ListOpenAsync());

        t.Time.Advance(TimeSpan.FromMinutes(1));
        await t.Orders.ExpireDueAsync();
        Assert.Empty(await t.Orders.ListOpenAsync());
        Assert.Equal([Pc03], closed);
        using var db = t.Db();
        Assert.Equal(OrderStatus.Expired, (await db.PendingOrders.SingleAsync()).Status);
        Assert.Equal(1, await db.LedgerEntries.CountAsync()); // only the ticket sale
    }

    [Fact]
    public async Task Terima_creates_payment_and_ledger_and_adds_hours()
    {
        using var t = new TestDb();
        var (op, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(2, PayMethod.Cash));
        var order = (await t.Orders.ListOpenAsync()).Single();

        await t.Sales.AcceptOrderAsync(op, order.Id, cashReceived: 20_000);

        using var db = t.Db();
        var ledger = await db.LedgerEntries.OrderBy(l => l.Id).LastAsync();
        Assert.Equal(LedgerSource.BillingCash, ledger.Source);
        Assert.Equal(16_000, ledger.Amount);
        Assert.Equal(op.Operator!.Id, ledger.OperatorId);
        Assert.Equal(op.Shift!.Id, ledger.ShiftId);
        Assert.Equal(OrderStatus.Accepted, (await db.PendingOrders.SingleAsync()).Status);
        Assert.Equal(3 * 3600, (await t.Agents.GetStateAsync(Pc03)).SecondsLeft);
    }

    [Fact]
    public async Task Tolak_gives_no_income_and_needs_reason()
    {
        using var t = new TestDb();
        var (op, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(2, PayMethod.Cash));
        var order = (await t.Orders.ListOpenAsync()).Single();

        await Assert.ThrowsAsync<ArgumentException>(() => t.Orders.RejectAsync(op, order.Id, " "));
        await t.Orders.RejectAsync(op, order.Id, "Tamu tidak jadi bayar");

        using var db = t.Db();
        Assert.Equal(OrderStatus.Rejected, (await db.PendingOrders.SingleAsync()).Status);
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.OrderRejected));
    }

    [Fact]
    public async Task Grace_waits_while_cash_order_pending_then_resumes_after_terima()
    {
        using var t = new TestDb();
        var (op, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();
        Assert.Equal(PcScreen.Grace, (await t.Agents.GetStateAsync(Pc03)).Screen);

        await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(1, PayMethod.Cash));
        t.Time.Advance(TimeSpan.FromSeconds(90));
        await t.Ticker.TickOnceAsync();
        var state = await t.Agents.GetStateAsync(Pc03);
        Assert.Equal(PcScreen.Grace, state.Screen);   // not ended: waiting for the cashier
        Assert.True(state.GracePaused);

        await t.Sales.AcceptOrderAsync(op, (await t.Orders.ListOpenAsync()).Single().Id, 8_000);
        Assert.Equal(PcScreen.Playing, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Grace_ends_after_30_seconds_and_pc_is_free()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();
        Assert.Equal(30, (await t.Agents.GetStateAsync(Pc03)).GraceSecondsLeft);

        t.Time.Advance(TimeSpan.FromSeconds(30));
        await t.Ticker.TickOnceAsync();
        Assert.Equal(PcScreen.Locked, (await t.Agents.GetStateAsync(Pc03)).Screen);
        Assert.Equal(PcStatus.Kosong, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);
    }

    [Fact]
    public async Task Ticker_sends_warnings_at_10_5_1_minutes_once_each()
    {
        using var t = new TestDb();
        var (_, code, pin) = await SellTicketAsync(t);
        await t.Agents.LoginTicketAsync(Pc03, code, pin);
        var warned = new List<int>();
        t.Ticker.Warned += (_, m) => warned.Add(m);

        for (var minute = 1; minute <= 59; minute++)
        {
            t.Time.Advance(TimeSpan.FromMinutes(1));
            await t.Ticker.TickOnceAsync();
            await t.Ticker.TickOnceAsync(); // a second tick must not repeat a warning
        }

        Assert.Equal([10, 5, 1], warned);
    }
}
