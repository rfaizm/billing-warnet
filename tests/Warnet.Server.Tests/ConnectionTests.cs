using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Alur 10: a PC loses its connection, the app is closed / restarted, the internet is down.
public class ConnectionTests
{
    private const int Window = ConnectionRules.DefaultWindowSeconds;

    private static async Task<OperatorSession> GuestOnAsync(TestDb t, int pc, int hours = 2)
    {
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, hours, PcId: pc), 1_000_000);
        await t.Ticker.TickOnceAsync();
        return op;
    }

    private static async Task TickAsync(TestDb t, int seconds = 1)
    {
        t.Time.Advance(TimeSpan.FromSeconds(seconds));
        await t.Ticker.TickOnceAsync();
    }

    private static PcSession Session(TestDb t, int pc)
    {
        using var db = t.Db();
        return db.Sessions.AsNoTracking().Where(s => s.PcId == pc).OrderByDescending(s => s.Id).First();
    }

    private static async Task<long> SecondsLeftAsync(TestDb t, int pc) =>
        (await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == pc).SecondsLeft;

    [Fact]
    public async Task Disconnected_pc_stops_the_clock_and_a_guest_needs_a_decision_at_the_limit()
    {
        using var t = new TestDb();
        await GuestOnAsync(t, 7);
        await TickAsync(t, 30);
        t.Heartbeats.Forget(7);
        await TickAsync(t);
        var left = await SecondsLeftAsync(t, 7);
        Assert.True(Session(t, 7).Disconnected);

        await TickAsync(t, Window - 2);
        Assert.Equal(left, await SecondsLeftAsync(t, 7));   // no time taken while disconnected
        var card = (await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == 7);
        Assert.Equal("Terputus", card.Flag);
        Assert.False(card.Lost!.NeedsDecision);

        await TickAsync(t, 2);                              // limit passed
        card = (await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == 7);
        Assert.Equal("Perlu keputusan", card.Flag);
        Assert.True(Session(t, 7).IsRunning);               // a guest without ticket is never ended by itself

        t.Heartbeats.Beat(7);                               // back before anyone decided: the session goes on
        await TickAsync(t);
        Assert.False(Session(t, 7).Disconnected);
        Assert.Equal(ConnectionRules.ReconnectedText, (await t.Agents.GetStateAsync(7)).Notice);
        await TickAsync(t, 61);
        Assert.True(await SecondsLeftAsync(t, 7) < left);   // the clock runs again
    }

    [Fact]
    public async Task Member_at_the_limit_ends_keeps_the_time_and_the_pc_tells_why()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var member = t.AddMember("nanda", "1234", (1, 300, TimeSpan.FromDays(2)));
        Assert.True((await t.Agents.LoginMemberAsync(3, "nanda", "1234")).Ok);
        Assert.True((await t.Agents.StartMemberSessionAsync(3)).Ok);
        await TickAsync(t, 60);                              // 1 minute played
        t.Heartbeats.Forget(3);
        await TickAsync(t);                                  // noticed
        await TickAsync(t, Window - 1);
        Assert.True(Session(t, 3).IsRunning);
        await TickAsync(t);
        Assert.False(Session(t, 3).IsRunning);
        using (var db = t.Db())
            Assert.Equal(299, db.HourBatches.Where(b => b.MemberId == member).Sum(b => b.MinutesBalance));
        t.Heartbeats.Beat(3);
        Assert.Equal(ConnectionRules.LostTooLongText(ticket: false), (await t.Agents.GetStateAsync(3)).Notice);
        _ = op;
    }

    [Fact]
    public async Task Ticket_at_the_limit_ends_and_the_time_stays_on_the_ticket()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, 1, 1), 100_000);
        Assert.True((await t.Agents.LoginTicketAsync(4, sale.Ticket!.Code, sale.Ticket.Pin)).Ok);
        t.Heartbeats.Forget(4);
        await TickAsync(t);
        await TickAsync(t, Window);
        Assert.False(Session(t, 4).IsRunning);
        Assert.Equal(ConnectionRules.LostTooLongText(ticket: true), (await t.Agents.GetStateAsync(4)).Notice);
        Assert.True((await t.Agents.LoginTicketAsync(5, sale.Ticket.Code, sale.Ticket.Pin)).Ok);   // log in again, on any PC
        Assert.Null((await t.Agents.GetStateAsync(5)).Notice);
    }

    [Fact]
    public async Task The_detection_gap_is_not_charged()
    {
        using var t = new TestDb();
        var hb = new HeartbeatMonitor(t.Time);   // heartbeats on the test clock
        var connection = new ConnectionService(t.Factory, t.Time, hb, t.Live);
        var ticker = new SessionTicker(t.Factory, t.Time, t.OpenPayments, t.WriteLock, connection: connection);
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, 1, PcId: 7), 100_000);
        hb.Beat(7);
        await ticker.TickOnceAsync();
        for (var i = 0; i < 50; i++) { t.Time.Advance(TimeSpan.FromSeconds(1)); hb.Beat(7); await ticker.TickOnceAsync(); }
        var atLastBeat = await SecondsLeftAsync(t, 7);
        for (var i = 0; i < 20; i++) { t.Time.Advance(TimeSpan.FromSeconds(1)); await ticker.TickOnceAsync(); }   // cable out: noticed after 15 s
        Assert.True(Session(t, 7).Disconnected);
        Assert.Equal(atLastBeat, await SecondsLeftAsync(t, 7));
    }

    [Fact]
    public async Task Replacement_ticket_is_rp0_not_a_sale_same_class_valid_24_hours()
    {
        using var t = new TestDb();
        var op = await GuestOnAsync(t, 7, hours: 1);
        await TickAsync(t, 600);                             // 10 minutes played
        t.Heartbeats.Forget(7);
        await TickAsync(t);
        int ledger, payments;
        using (var db = t.Db()) (ledger, payments) = (db.LedgerEntries.Count(), db.Payments.Count());
        var shiftBefore = await t.Tx.NumbersAsync(op.Shift!.Id);

        var (doc, ticketId) = await t.Control.MakeReplacementTicketAsync(op, 7);
        Assert.True(doc.IsReplacement);
        Assert.Equal(0, doc.Price);
        Assert.Equal("00:50:00", doc.PackageText);
        Assert.Contains(TicketLayout.Lines(doc, 58), l => l.Contains("TIKET PENGGANTI"));
        Assert.False(Session(t, 7).IsRunning);
        using (var db = t.Db())
        {
            Assert.Equal((ledger, payments), (db.LedgerEntries.Count(), db.Payments.Count()));   // not a sale
            var ticket = db.GuestTickets.Single(x => x.Id == ticketId);
            Assert.True(ticket.IsReplacement);
            Assert.Equal(7, ticket.SourcePcNumber);
            Assert.True(ticket.ValidUntilUtc >= t.Time.GetUtcNow().UtcDateTime.AddHours(24));
            Assert.Equal(50, db.HourBatches.Where(b => b.TicketId == ticketId).Sum(b => b.MinutesBalance));
            Assert.Contains(db.AuditLogs, a => a.Action == AuditActions.ReplacementTicket);
        }
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(shiftBefore), System.Text.Json.JsonSerializer.Serialize(await t.Tx.NumbersAsync(op.Shift.Id)));
        Assert.True((await t.Agents.LoginTicketAsync(8, doc.Code, doc.Pin)).Ok);   // same class, another PC
    }

    [Fact]
    public async Task Pc_back_while_the_confirm_box_is_open_changes_nothing()
    {
        using var t = new TestDb();
        var op = await GuestOnAsync(t, 7);
        t.Heartbeats.Forget(7);
        await TickAsync(t);
        t.Heartbeats.Beat(7);                                // back, before the ticker noticed
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.EndDisconnectedAsync(op, 7));
        Assert.Equal(ConnectionRules.StillConnectedText, ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.MakeReplacementTicketAsync(op, 7));
        Assert.True(Session(t, 7).IsRunning);
    }

    [Fact]
    public async Task End_session_of_a_disconnected_guest_and_its_cash_order_is_cancelled()
    {
        using var t = new TestDb();
        var op = await GuestOnAsync(t, 7);
        Assert.NotNull((await t.Agents.RequestPurchaseAsync(7, new Warnet.Contracts.PurchaseRequest(1, Warnet.Contracts.PayMethod.Cash))).Order);
        t.Heartbeats.Forget(7);
        await TickAsync(t);
        Assert.Contains("hangus", await t.Control.EndDisconnectedAsync(op, 7));
        Assert.False(Session(t, 7).IsRunning);
        using var db = t.Db();
        Assert.All(db.PendingOrders, o => Assert.Equal(OrderStatus.Cancelled, o.Status));
    }

    [Fact]
    public async Task Move_from_a_disconnected_pc_continues_on_the_new_pc_and_marks_the_old_one()
    {
        using var t = new TestDb();
        var op = await GuestOnAsync(t, 7);
        t.Heartbeats.Forget(7);
        await TickAsync(t);
        var left = await SecondsLeftAsync(t, 7);
        await t.Control.MoveAsync(op, 7, 8, MoveReasons.Broken, "kabel");
        var s = Session(t, 8);
        Assert.Equal(8, s.PcId);
        Assert.False(s.Disconnected);
        Assert.Equal(left, await SecondsLeftAsync(t, 8));
        using var db = t.Db();
        Assert.True(db.Pcs.Single(p => p.Id == 7).NeedsCheck);
    }

    [Fact]
    public async Task App_off_for_hours_ends_nothing_and_charges_nothing_then_a_fresh_window()
    {
        using var t = new TestDb();
        var member = t.AddMember("nanda", "1234", (1, 300, TimeSpan.FromDays(2)));
        var op = await t.BudiOnShiftAsync();
        Assert.True((await t.Agents.LoginMemberAsync(3, "nanda", "1234")).Ok);
        Assert.True((await t.Agents.StartMemberSessionAsync(3)).Ok);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, 2, PcId: 7), 1_000_000);
        await t.Ticker.TickOnceAsync();
        var left = await SecondsLeftAsync(t, 7);

        // The app is off for 5 hours, then starts again: new services, nothing connected yet.
        t.Time.Advance(TimeSpan.FromHours(5));
        var hb = new HeartbeatMonitor(t.Time);
        var connection = new ConnectionService(t.Factory, t.Time, hb, t.Live);
        var ticker = new SessionTicker(t.Factory, t.Time, t.OpenPayments, t.WriteLock, connection: connection);
        await ticker.ContinueAfterPauseAsync();
        await ticker.TickOnceAsync();
        Assert.True(Session(t, 3).IsRunning);
        Assert.True(Session(t, 7).IsRunning);
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime, Session(t, 3).DisconnectedAtUtc);   // window counted from app start

        // PC 07 connects again; PC 03 stays away almost the whole window.
        hb.Beat(7);
        for (var i = 0; i < Window - 60; i += 60) { t.Time.Advance(TimeSpan.FromSeconds(60)); hb.Beat(7); await ticker.TickOnceAsync(); }
        Assert.True(Session(t, 3).IsRunning);
        Assert.False(Session(t, 7).Disconnected);
        Assert.True(left - await SecondsLeftAsync(t, 7) < Window);   // only the time after reconnecting was charged
        using var db = t.Db();
        Assert.Equal(300, db.HourBatches.Where(b => b.MemberId == member).Sum(b => b.MinutesBalance));
    }

    [Fact]
    public async Task Qris_open_when_the_internet_drops_is_never_closed_unchecked_and_settled_once_after()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var p = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.GuestTicket, 1, 1));
        t.Internet.DevDown = true;
        Assert.False(t.Sales.QrisAvailable);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.GuestTicket, 1, 1)));
        await Assert.ThrowsAsync<HttpRequestException>(() => t.Sales.CheckQrisAsync(p.Id, "Budi"));
        var cancel = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Sales.CancelQrisAsync(p.Id));
        Assert.Equal(SaleService.PaymentCheckText, cancel.Message);
        t.Time.Advance(TimeSpan.FromMinutes(30));            // far past the QR expiry
        using (var db = t.Db()) Assert.Equal(PaymentStatus.Pending, db.Payments.Single(x => x.Id == p.Id).Status);

        t.Internet.DevDown = false;                          // back: the customer had paid
        t.Midtrans.TransactionStatus = "settlement";
        var first = await t.Sales.CheckQrisAsync(p.Id, "Budi");
        var second = await t.Sales.CheckQrisAsync(p.Id, "Budi");
        Assert.Equal(PaymentStatus.Paid, first.Status);
        Assert.Null(second.Result);
        using (var db = t.Db())
        {
            Assert.Single(db.LedgerEntries);
            Assert.Single(db.GuestTickets);
        }
    }

    [Fact]
    public async Task Pc_gets_qris_off_and_the_reconnect_window_setting_is_logged()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.Internet.DevDown = true;
        Assert.True((await t.Agents.GetStateAsync(3)).QrisOff);
        t.Internet.DevDown = false;
        await t.Connection.SetWindowSecondsAsync(op, 15 * 60);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Connection.SetWindowSecondsAsync(op, 7 * 60));
        Assert.Equal(900, await t.Connection.WindowSecondsAsync());
        using var db = t.Db();
        Assert.Contains(db.AuditLogs, a => a.Action == AuditActions.SettingChanged && a.Detail!.Contains("10 menit -> 15 menit"));
    }
}
