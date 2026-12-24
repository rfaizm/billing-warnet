using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 6d: "Nyalakan PC" (Wake-on-LAN) and "sesi tunggu" (session sold on an Offline PC).
public class WaitingSessionTests
{
    private const int Regular = 1;
    private const int Pc07 = 7, Pc08 = 8;
    private const string Mac07 = "AA-BB-CC-DD-EE-07";

    // PC 07 connected once (MAC known), then switched off.
    private static async Task<OperatorSession> Pc07OffAsync(TestDb t, bool macKnown = true)
    {
        if (macKnown) await t.Agents.HelloAsync(new AgentHello(Pc07, AgentService.DevToken, "aa:bb:cc:dd:ee:07"));
        t.Heartbeats.Forget(Pc07);
        return await t.BudiOnShiftAsync();
    }

    private static Task SellWaitingAsync(TestDb t, OperatorSession op) =>
        t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc07), 8_000);

    private static async Task ConnectAsync(TestDb t, int pc)
    {
        t.Heartbeats.Beat(pc);
        await t.Control.AgentConnectedAsync(pc);
    }

    private static async Task TickAsync(TestDb t, TimeSpan by)
    {
        t.Time.Advance(by);
        await t.Ticker.TickOnceAsync();
    }

    private static async Task<PcCard> CardAsync(TestDb t, int pc) => (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == pc);
    private static PcSession? Running(TestDb t, int pc) { using var db = t.Db(); return db.Sessions.SingleOrDefault(s => s.PcId == pc && s.State != SessionState.Ended); }

    [Fact]
    public void Magic_packet_is_6_times_FF_then_the_MAC_16_times()
    {
        var p = WakeOnLanPacket.Build("aa:bb:cc:dd:ee:07");
        Assert.Equal(102, p.Length);
        Assert.All(p.Take(6), b => Assert.Equal(0xFF, b));
        for (var i = 0; i < 16; i++) Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0x07 }, p.Skip(6 + i * 6).Take(6));
        Assert.Equal(Mac07, WakeOnLanPacket.Normalize("AABBCCDDEE07"));
        Assert.Null(WakeOnLanPacket.Normalize("not a mac"));
        Assert.Null(WakeOnLanPacket.Normalize("00:00:00:00:00:00"));
    }

    [Fact]
    public async Task Agent_reports_its_MAC_on_hello()
    {
        using var t = new TestDb();
        await t.Agents.HelloAsync(new AgentHello(Pc07, AgentService.DevToken, "aa:bb:cc:dd:ee:07"));
        using var db = t.Db();
        Assert.Equal(Mac07, db.Pcs.Single(p => p.Id == Pc07).MacAddress);
    }

    [Fact]
    public async Task Waiting_session_time_does_not_run_and_the_PC_is_woken()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);

        await SellWaitingAsync(t, op);
        await TickAsync(t, TimeSpan.FromMinutes(2));

        Assert.Equal([Mac07], t.Wake.Sent);
        Assert.True(Running(t, Pc07)!.IsWaiting);
        var card = await CardAsync(t, Pc07);
        Assert.Equal((3600L, "Menunggu menyala"), (card.SecondsLeft, card.Flag));
        Assert.Equal([PcActions.Wake, PcActions.WaitingSold], (await t.Control.HistoryAsync(Pc07)).Select(h => h.Action));
        Assert.Equal(8_000, (await t.Tx.NumbersAsync(op.Shift!.Id)).Total);   // paid: counts in this shift
    }

    [Fact]
    public async Task Session_starts_once_when_the_PC_connects()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await TickAsync(t, TimeSpan.FromMinutes(2));

        await ConnectAsync(t, Pc07);
        var started = Running(t, Pc07)!.StartedAtUtc;
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime, started);
        await TickAsync(t, TimeSpan.FromMinutes(1));
        await ConnectAsync(t, Pc07);   // reconnects (e.g. LAN hiccup) do not restart the time
        await ConnectAsync(t, Pc07);
        await TickAsync(t, TimeSpan.FromMinutes(1));

        Assert.Equal(started, Running(t, Pc07)!.StartedAtUtc);
        Assert.Equal(58 * 60, (await t.Agents.GetStateAsync(Pc07)).SecondsLeft);
        Assert.Null((await CardAsync(t, Pc07)).Flag);
        Assert.Single(await t.Control.HistoryAsync(Pc07, 10), h => h.Action == PcActions.WaitingStarted);
    }

    [Fact]
    public async Task After_3_minutes_the_card_says_Tidak_menyala()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await TickAsync(t, TimeSpan.FromMinutes(2));
        Assert.False((await CardAsync(t, Pc07)).TooLong);
        await TickAsync(t, TimeSpan.FromMinutes(1));
        Assert.Equal("Tidak menyala", (await CardAsync(t, Pc07)).Flag);
    }

    [Fact]
    public async Task Unknown_MAC_still_starts_when_the_power_button_is_pressed()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t, macKnown: false);
        await SellWaitingAsync(t, op);

        Assert.Empty(t.Wake.Sent);
        Assert.Contains("tekan tombol power", (await t.Control.HistoryAsync(Pc07)).First().Detail);
        await ConnectAsync(t, Pc07);
        Assert.False(Running(t, Pc07)!.IsWaiting);
    }

    [Fact]
    public async Task Cancel_returns_the_money_without_owner_pin_and_ends_the_session()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);

        var msg = await t.Control.CancelWaitingAsync(op, Pc07);

        Assert.Contains("Kembalikan Rp8.000 tunai", msg);
        Assert.Null(Running(t, Pc07));
        var row = (await t.Tx.ListAsync(op.Shift!.Id)).Single();
        Assert.Equal(VoidReasons.PcDidNotStart, row.Void!.Reason);
        Assert.Equal(0, (await t.Tx.NumbersAsync(op.Shift.Id)).Total);
        using (var db = t.Db()) Assert.Equal(0, db.AuditLogs.Count(a => a.Action == AuditActions.OwnerPinOk || a.Action == AuditActions.OwnerPinFailed));

        await ConnectAsync(t, Pc07);   // the PC turns on later: nothing starts
        Assert.Null(Running(t, Pc07));
        Assert.Equal(PcStatus.Kosong, (await CardAsync(t, Pc07)).Status);
    }

    [Fact]
    public async Task Cancel_of_a_QRIS_waiting_session_gives_the_money_back_in_cash()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        var p = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc07));
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");

        Assert.Contains("QRIS dikembalikan tunai", await t.Control.CancelWaitingAsync(op, Pc07));
        var refund = (await t.Tx.ListAsync(op.Shift!.Id)).First();
        Assert.True(refund.IsRefund);
        Assert.Equal(8_000, refund.Amount);
    }

    [Fact]
    public async Task Cancel_is_refused_once_the_PC_has_connected()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await ConnectAsync(t, Pc07);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.CancelWaitingAsync(op, Pc07));
        Assert.Equal("PC sudah menyala, sesi sudah mulai.", ex.Message);
        Assert.Null((await t.Tx.ListAsync(op.Shift!.Id)).Single().Void);
    }

    [Fact]
    public async Task Cancel_and_connect_at_the_same_time_never_do_both()
    {
        for (var round = 0; round < 10; round++)
        {
            using var t = new TestDb();
            var op = await Pc07OffAsync(t);
            await SellWaitingAsync(t, op);
            t.Heartbeats.Beat(Pc07);

            var cancel = Task.Run(async () =>
            {
                try { await t.Control.CancelWaitingAsync(op, Pc07); return true; }
                catch (InvalidOperationException) { return false; }
            });
            var connect = Task.Run(() => t.Control.AgentConnectedAsync(Pc07));
            await Task.WhenAll(cancel, connect);

            var refunded = (await t.Tx.ListAsync(op.Shift!.Id)).Single().Void is not null;
            var playing = Running(t, Pc07) is { IsWaiting: false };
            Assert.Equal(cancel.Result, refunded);
            Assert.True(refunded ^ playing, $"round {round}: refunded={refunded}, playing={playing}");
        }
    }

    [Fact]
    public async Task Moving_a_waiting_session_starts_the_time_on_the_new_PC()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await TickAsync(t, TimeSpan.FromMinutes(4));

        await t.Control.MoveAsync(op, Pc07, Pc08, MoveReasons.Broken, "tidak mau nyala");
        await TickAsync(t, TimeSpan.FromMinutes(1));

        Assert.Null(Running(t, Pc07));
        Assert.Equal(59 * 60, (await t.Agents.GetStateAsync(Pc08)).SecondsLeft);
        using var db = t.Db();
        Assert.True(db.Pcs.Single(p => p.Id == Pc07).NeedsCheck);
    }

    [Fact]
    public async Task Waiting_session_survives_an_operator_app_restart()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);

        // "Restart": new services on the same database (in-memory state is gone).
        var heartbeats = new HeartbeatMonitor(t.Time);
        var live = new PcLive(t.Time);
        var ticker = new SessionTicker(t.Factory, t.Time, new OpenPayments(), new WriteLock());
        var dashboard = new DashboardService(t.Factory, t.Time, heartbeats, live);
        t.Time.Advance(TimeSpan.FromMinutes(10));
        await ticker.TickOnceAsync();

        var card = (await dashboard.GetCardsAsync()).Single(c => c.Number == Pc07);
        Assert.Equal((3600L, "Tidak menyala"), (card.SecondsLeft, card.Flag));
    }

    [Fact]
    public async Task Waiting_session_cannot_be_paused_logged_out_or_given_free_time()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.PauseAsync(op, Pc07));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.ForceLogoutAsync(op, Pc07));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.AdjustTimeAsync(op, Pc07, 15, TimeAdjust.Promo, null));
        Assert.True(Running(t, Pc07)!.IsWaiting);
    }

    [Fact]
    public async Task Nyalakan_PC_sends_the_signal_and_says_when_there_is_no_answer()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t, macKnown: false);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.WakeAsync(op, Pc07));
        Assert.Contains("harus tersambung sekali dulu", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.WakeAsync(op, Pc08));   // online already

        await t.Agents.HelloAsync(new AgentHello(Pc07, AgentService.DevToken, Mac07));
        await t.Control.WakeAsync(op, Pc07);
        Assert.Equal([Mac07], t.Wake.Sent);
        Assert.Equal("Menyala…", (await CardAsync(t, Pc07)).Flag);

        t.Time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal("Tidak merespons", (await CardAsync(t, Pc07)).Flag);

        await ConnectAsync(t, Pc07);
        var card = await CardAsync(t, Pc07);
        Assert.Equal((PcStatus.Kosong, (string?)null), (card.Status, card.Flag));
    }

    [Fact]
    public async Task Cancel_after_the_selling_shift_closed_is_refused()
    {
        using var t = new TestDb();
        var op = await Pc07OffAsync(t);
        await SellWaitingAsync(t, op);
        await t.ShiftClose.CloseAsync(op, 108_000, null);

        var andi = new OperatorSession(t.Time);
        var a = (await t.Operators.LoginAsync("andi", "1234"))!;
        andi.SignIn(a, (await t.Shifts.OpenAsync(a.Id, 108_000, zeroConfirmed: false)).Shift!);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.CancelWaitingAsync(andi, Pc07));
        Assert.Contains("Shift yang menjual sesi ini sudah ditutup", ex.Message);
        Assert.Contains("Pindah ke PC lain", ex.Message);   // tells the operator what to do
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.CancelWaitingAsync(andi, Pc07));   // no PIN way around it (Faiz: "Tidak boleh")
        Assert.True(Running(t, Pc07)!.IsWaiting);   // still waiting: can be moved
    }
}
