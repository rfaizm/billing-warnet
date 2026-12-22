using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 6: Kendali PC (atur waktu, kunci, logout paksa, restart, matikan, pindah, perlu dicek, blokir aplikasi).
public class PcControlTests
{
    private const int Regular = 1;
    private const int Pc03 = 3, Pc04 = 4, Pc05 = 5, Pc15Premium = 15;

    // Guest with a 1-hour ticket playing on PC 03.
    private static async Task<(OperatorSession Op, string Code)> TicketOnPc03Async(TestDb t, int hours = 1)
    {
        var op = await t.BudiOnShiftAsync();
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, hours), 1_000_000);
        Assert.True((await t.Agents.LoginTicketAsync(Pc03, sale.Ticket!.Code, sale.Ticket.Pin)).Ok);
        return (op, sale.Ticket.Code);
    }

    private static async Task<long> SecondsLeftAsync(TestDb t, int pc) => (await t.Agents.GetStateAsync(pc)).SecondsLeft;

    private static async Task TickAsync(TestDb t, TimeSpan by)
    {
        t.Time.Advance(by);
        await t.Ticker.TickOnceAsync();
    }

    [Fact]
    public async Task Free_time_adds_minutes_and_a_Rp0_line_that_is_not_income_and_not_voidable()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);

        var msg = await t.Control.AdjustTimeAsync(op, Pc03, 30, TimeAdjust.Compensation, null);

        Assert.Equal("PC 03: +30 menit gratis.", msg);
        Assert.Equal(90 * 60, await SecondsLeftAsync(t, Pc03));
        var row = (await t.Tx.ListAsync(op.Shift!.Id)).First();
        Assert.True(row.IsFree);
        Assert.Equal(0, row.Amount);
        Assert.Equal("Waktu gratis +30 menit PC 03 · Kompensasi PC error", row.Description);
        Assert.Equal("Gratis", row.SourceText);
        Assert.False((await t.Tx.PreviewVoidAsync(row.Id)).Allowed);
        Assert.Equal(8_000, (await t.Tx.NumbersAsync(op.Shift.Id)).Total);   // only the ticket is income
        Assert.Equal("Tambah waktu", (await t.Control.HistoryAsync(Pc03)).Single().Action);
    }

    [Fact]
    public async Task Adding_more_than_30_minutes_needs_the_owner_pin()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Control.AdjustTimeAsync(op, Pc03, 60, TimeAdjust.Promo, null, "111111"));
        Assert.Equal("PIN owner salah.", ex.Message);
        Assert.Equal(3600, await SecondsLeftAsync(t, Pc03));
        using (var db = t.Db()) Assert.Equal(1, db.Shifts.Single().FailedPinAttempts);

        await t.Control.AdjustTimeAsync(op, Pc03, 60, TimeAdjust.Promo, null, TestDb.Pin);
        Assert.Equal(2 * 3600, await SecondsLeftAsync(t, Pc03));
    }

    [Fact]
    public async Task Reason_is_required_and_Lainnya_needs_a_note()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.AdjustTimeAsync(op, Pc03, 15, null, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.AdjustTimeAsync(op, Pc03, 15, TimeAdjust.Other, "x"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.AdjustTimeAsync(op, Pc03, 20, TimeAdjust.Promo, null));
        await t.Control.AdjustTimeAsync(op, Pc03, 15, TimeAdjust.Other, "lampu mati");
    }

    [Fact]
    public async Task Subtracting_takes_time_away_but_not_all_of_it()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);

        await t.Control.AdjustTimeAsync(op, Pc03, -30, TimeAdjust.WrongInput, null);
        Assert.Equal(30 * 60, await SecondsLeftAsync(t, Pc03));
        using (var db = t.Db()) Assert.Equal(30, db.HourBatches.Single().MinutesVoided);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.AdjustTimeAsync(op, Pc03, -30, TimeAdjust.WrongInput, null));
        Assert.Contains("Logout paksa", ex.Message);
    }

    [Fact]
    public async Task Member_free_time_goes_to_the_members_hours_for_24_hours()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var memberId = t.AddMember("nanda", "1234", (Regular, 60, TimeSpan.FromDays(7)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        Assert.True((await t.Agents.StartMemberSessionAsync(Pc03)).Ok);

        await t.Control.AdjustTimeAsync(op, Pc03, 15, TimeAdjust.Compensation, null);

        using var db = t.Db();
        var free = db.HourBatches.Single(b => b.Source == BatchSource.Compensation);
        Assert.Equal(memberId, free.MemberId);
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime.AddHours(24), free.ExpiresAtUtc);
        Assert.Equal(75 * 60, await SecondsLeftAsync(t, Pc03));
    }

    [Fact]
    public async Task Free_time_on_a_PC_in_grace_continues_the_session()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);
        await TickAsync(t, TimeSpan.FromMinutes(60));
        Assert.Equal(PcScreen.Grace, (await t.Agents.GetStateAsync(Pc03)).Screen);

        await t.Control.AdjustTimeAsync(op, Pc03, 15, TimeAdjust.Compensation, null);

        Assert.Equal(PcScreen.Playing, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Kunci_stops_the_clock_until_Buka_kunci()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);

        await t.Control.PauseAsync(op, Pc03);
        await TickAsync(t, TimeSpan.FromMinutes(5));
        var state = await t.Agents.GetStateAsync(Pc03);
        Assert.Equal(PcScreen.Paused, state.Screen);
        Assert.Equal(3600, state.SecondsLeft);
        Assert.Equal("Dijeda", (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Flag);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.PauseAsync(op, Pc03));

        await t.Control.ResumeAsync(op, Pc03);
        await TickAsync(t, TimeSpan.FromMinutes(5));
        Assert.Equal(55 * 60, await SecondsLeftAsync(t, Pc03));
        Assert.Equal(["Buka kunci", "Kunci"], (await t.Control.HistoryAsync(Pc03)).Select(h => h.Action));
    }

    [Fact]
    public async Task Logout_paksa_keeps_ticket_hours_but_guest_hours_are_lost()
    {
        using var t = new TestDb();
        var (op, code) = await TicketOnPc03Async(t);
        var msg = await t.Control.ForceLogoutAsync(op, Pc03);
        Assert.Contains($"tetap di tiket {code}", msg);
        Assert.Equal(PcScreen.Locked, (await t.Agents.GetStateAsync(Pc03)).Screen);

        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc04), 8_000);
        Assert.Contains("hangus", await t.Control.ForceLogoutAsync(op, Pc04));
        using var db = t.Db();
        Assert.Equal(0, db.HourBatches.Where(b => b.SessionId != null).Sum(b => b.MinutesBalance));
    }

    [Fact]
    public async Task Restart_stops_the_clock_and_the_session_continues_when_the_PC_is_back()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);
        var sent = new List<(int, AgentCommand)>();
        t.Control.CommandRequested += (pc, cmd) => sent.Add((pc, cmd));

        await t.Control.RestartAsync(op, Pc03);
        await TickAsync(t, TimeSpan.FromSeconds(12));

        Assert.Equal([(Pc03, AgentCommand.Restart)], sent);
        Assert.Equal("Restart…", (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Flag);
        Assert.Equal(3600, await SecondsLeftAsync(t, Pc03));

        await t.Control.AgentConnectedAsync(Pc03);   // Hello again
        await TickAsync(t, TimeSpan.FromMinutes(1));
        Assert.Equal(59 * 60, await SecondsLeftAsync(t, Pc03));
        Assert.Null((await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Flag);
    }

    [Fact]
    public async Task Matikan_ends_the_session_and_the_PC_is_offline_until_it_connects_again()
    {
        using var t = new TestDb();
        var (op, code) = await TicketOnPc03Async(t);
        var sent = new List<AgentCommand>();
        t.Control.CommandRequested += (_, cmd) => sent.Add(cmd);

        Assert.Contains($"tetap di tiket {code}", await t.Control.ShutdownAsync(op, Pc03));

        var card = (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3);
        Assert.Equal((PcStatus.Offline, "Dimatikan operator"), (card.Status, card.Flag));
        Assert.Equal([AgentCommand.Shutdown], sent);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.RestartAsync(op, Pc03));

        t.Heartbeats.Beat(Pc03);
        await t.Control.AgentConnectedAsync(Pc03);
        Assert.Equal(PcStatus.Kosong, (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Status);
    }

    [Fact]
    public async Task Pindah_PC_moves_the_time_and_PC_rusak_marks_the_old_PC_Perlu_dicek()
    {
        using var t = new TestDb();
        var (op, code) = await TicketOnPc03Async(t);
        await TickAsync(t, TimeSpan.FromMinutes(10));
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc04), 8_000);

        var targets = (await t.Control.MoveTargetsAsync(Pc03)).Select(x => x.Number).ToList();
        Assert.DoesNotContain(Pc04, targets);         // busy
        Assert.DoesNotContain(Pc15Premium, targets);  // other class
        Assert.Contains(Pc05, targets);

        await t.Control.MoveAsync(op, Pc03, Pc05, MoveReasons.Broken, null);

        var moved = await t.Agents.GetStateAsync(Pc05);
        Assert.Equal((PcScreen.Playing, code, 50 * 60L), (moved.Screen, moved.TicketCode, moved.SecondsLeft));
        Assert.Equal(PcScreen.Checking, (await t.Agents.GetStateAsync(Pc03)).Screen);
        Assert.Equal("Perlu dicek", (await t.Dashboard.GetCardsAsync()).Single(c => c.Number == 3).Flag);

        // Login on the old PC is refused until "Tandai OK".
        var ticket = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Regular, 1), 8_000);
        Assert.Equal(AgentService.CheckingText, (await t.Agents.LoginTicketAsync(Pc03, ticket.Ticket!.Code, ticket.Ticket.Pin)).Error);
        await t.Control.MarkOkAsync(op, Pc03);
        Assert.True((await t.Agents.LoginTicketAsync(Pc03, ticket.Ticket.Code, ticket.Ticket.Pin)).Ok);

        Assert.Contains((await t.Control.HistoryAsync(Pc05)), h => h.Action == PcActions.MovedIn && h.Detail!.StartsWith("dari PC 03"));
    }

    [Fact]
    public async Task Pindah_PC_works_from_an_offline_PC_but_not_to_another_class()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);
        t.Heartbeats.Forget(Pc03);

        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.MoveAsync(op, Pc03, Pc15Premium, MoveReasons.CustomerRequest, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.MoveAsync(op, Pc03, Pc04, null, null));
        await t.Control.MoveAsync(op, Pc03, Pc04, MoveReasons.CustomerRequest, null);

        using var db = t.Db();
        Assert.Equal(Pc04, db.Sessions.Single(s => s.State != SessionState.Ended).PcId);
        Assert.False(db.Pcs.Single(p => p.Id == Pc03).NeedsCheck);
    }

    [Fact]
    public async Task Blocked_apps_apply_to_all_PCs_and_system_apps_cannot_be_blocked()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        List<string>? pushed = null;
        t.Control.BlocklistChanged += list => pushed = list;

        await t.Control.BlockAppAsync(op, Pc03, "Steam");
        Assert.Equal(["steam.exe"], pushed);
        Assert.Equal(["steam.exe"], await t.Control.BlocklistAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.BlockAppAsync(op, Pc03, "steam.exe"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.BlockAppAsync(op, Pc03, "explorer.exe"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.BlockAppAsync(op, Pc03, "Warnet.Agent.UI.exe"));

        await t.Control.UnblockAppAsync(op, Pc04, "steam.exe");
        Assert.Empty(pushed!);
        Assert.Equal(PcActions.UnblockApp, (await t.Control.HistoryAsync(Pc04)).Single().Action);
    }

    [Fact]
    public async Task Running_apps_reported_by_the_PC_are_kept_per_PC()
    {
        using var t = new TestDb();
        t.Live.SetApps(Pc03, ["Chrome.exe", "steam", "chrome.exe"]);
        Assert.Equal(["chrome.exe", "steam.exe"], t.Live.Apps(Pc03));
        Assert.Empty(t.Live.Apps(Pc04));
    }

    [Fact]
    public async Task Actions_need_a_logged_in_operator_with_an_open_shift()
    {
        using var t = new TestDb();
        await TicketOnPc03Async(t);
        var nobody = new OperatorSession(t.Time);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Control.PauseAsync(nobody, Pc03));
        Assert.Equal("Login dan buka shift dulu.", ex.Message);
    }

    [Fact]
    public async Task Excel_and_reports_do_not_count_free_time_as_income()
    {
        using var t = new TestDb();
        var (op, _) = await TicketOnPc03Async(t);
        await t.Control.AdjustTimeAsync(op, Pc03, 30, TimeAdjust.Compensation, null);

        var reports = new ReportService(t.Factory, t.Tx);
        var day = DateOnly.FromDateTime(Fmt.ToJakarta(t.Time.GetUtcNow().UtcDateTime));
        var daily = await reports.DailyAsync(day);
        Assert.Equal(8_000, daily.Total);
        Assert.DoesNotContain("Gratis", daily.PerSource.Keys);
        Assert.Equal(60, (await reports.HoursAsync(day.Year, day.Month)).SoldMinutes);   // free minutes are not "sold"
    }
}
