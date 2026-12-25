using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 9: antrean. VIP = class 3 = PC 21-24 (small, easy to fill).
public class QueueTests
{
    private const int Vip = 3, Regular = 1;

    private static async Task<OperatorSession> SetupAsync(TestDb t, params int[] busyPcs)
    {
        var op = await t.BudiOnShiftAsync();
        foreach (var pc in busyPcs)
            await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, ClassOf(pc), 2, PcId: pc), 1_000_000);
        await t.Ticker.TickOnceAsync();   // first queue tick (the app has started)
        return op;
    }

    private static int ClassOf(int pc) => pc <= 14 ? 1 : pc <= 20 ? 2 : 3;

    private static QueueEntry Entry(TestDb t, string name)
    {
        using var db = t.Db();
        return db.QueueEntries.AsNoTracking().Single(e => e.Name == name);
    }

    private static async Task<int> AddAsync(TestDb t, OperatorSession op, string name, int cls = Vip, string? phone = null)
    {
        await t.Queue.AddAsync(op, name, phone, cls, QueueSource.WalkIn);
        return Entry(t, name).Id;
    }

    private static async Task TickAsync(TestDb t, int seconds = 1)
    {
        t.Time.Advance(TimeSpan.FromSeconds(seconds));
        await t.Ticker.TickOnceAsync();
    }

    // ---------------- order and holding ----------------

    [Fact]
    public async Task Line_order_is_per_class_and_the_first_gets_the_free_pc()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23, 24);
        await AddAsync(t, op, "Rizal");
        await AddAsync(t, op, "Andre");
        await AddAsync(t, op, "Dimas", Regular);   // Regular PCs are free: held at once
        Assert.Equal(QueueStatus.Called, Entry(t, "Dimas").Status);
        Assert.Equal(1, Entry(t, "Dimas").PcId);
        Assert.Equal(["Rizal", "Andre"], t.Queue.Snapshot.Line(Vip).Select(i => i.Name));

        await t.Agents.LogoutAsync(23);
        await TickAsync(t);
        Assert.Equal((QueueStatus.Called, (int?)23), (Entry(t, "Rizal").Status, Entry(t, "Rizal").PcId));
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Andre").Status);
        Assert.Equal(2, t.Queue.Snapshot.CalledCount);   // Rizal + Dimas called
    }

    [Fact]
    public async Task Add_while_a_pc_is_free_holds_it_at_once()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22);
        var msg = await t.Queue.AddAsync(op, "Siti", "081200002222", Vip, QueueSource.WhatsApp);
        Assert.Equal("Siti: PC 23 langsung ditahan 5 menit.", msg);
        Assert.Equal([24], t.Queue.Snapshot.Classes.Single(c => c.ClassId == Vip).FreePcNumbers);   // 23 is held, not free
    }

    [Fact]
    public async Task Duplicate_name_in_the_same_class_is_refused()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23, 24);
        await AddAsync(t, op, "Rizal");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.AddAsync(op, " rizal ", null, Vip, QueueSource.WalkIn));
        Assert.Equal("\"rizal\" sudah ada di antrean VIP. Tambahkan pembeda, contoh: rizal 2.", ex.Message);
        await t.Queue.AddAsync(op, "Rizal", null, Regular, QueueSource.WalkIn);   // other class: fine
        await AddAsync(t, op, "Rizal 2");
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.AddAsync(op, "R", null, Vip, QueueSource.WalkIn));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.AddAsync(op, "Budi", "0812", Vip, QueueSource.WalkIn));
    }

    // ---------------- every way a PC becomes free ----------------

    private static async Task<OperatorSession> WaitingForVipAsync(TestDb t)
    {
        var op = await SetupAsync(t, 21, 22, 23, 24);
        await AddAsync(t, op, "Rizal");
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        return op;
    }

    [Fact]
    public async Task Held_after_logout()
    {
        using var t = new TestDb();
        await WaitingForVipAsync(t);
        await t.Agents.LogoutAsync(22);
        await TickAsync(t);
        Assert.Equal(22, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Held_after_forced_logout()
    {
        using var t = new TestDb();
        var op = await WaitingForVipAsync(t);
        await t.Control.ForceLogoutAsync(op, 24);
        await TickAsync(t);
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Held_after_grace_ends()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        foreach (var pc in new[] { 21, 22, 23 }) await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Vip, 2, PcId: pc), 1_000_000);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Vip, 1, PcId: 24), 1_000_000);
        await t.Ticker.TickOnceAsync();
        await AddAsync(t, op, "Rizal");
        await TickAsync(t, 3600);   // time up -> grace
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        await TickAsync(t, 31);     // grace over -> logged out
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Held_after_a_void()
    {
        using var t = new TestDb();
        var op = await WaitingForVipAsync(t);
        long line;
        using (var db = t.Db()) line = db.LedgerEntries.OrderBy(l => l.Id).Last().Id;   // PC 24's sale, no minute used yet
        await t.Tx.VoidAsync(op, line, VoidReasons.WrongPackage, null, TestDb.Pin);
        await TickAsync(t);         // 0 minutes -> grace
        await TickAsync(t, 31);     // ended
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Held_after_the_customer_moved_away()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");                 // PC 24 held
        await t.Queue.ReleaseAsync(op, Entry(t, "Rizal").Id);   // "Lepas PC ini": 24 may be used by anyone
        await t.Control.MoveAsync(op, 21, 24, MoveReasons.CustomerRequest, null);
        await TickAsync(t);
        Assert.Equal(21, Entry(t, "Rizal").PcId);
        Assert.Empty(t.Queue.Snapshot.ReleasedPcIds);   // 24 was used: may be held again later
    }

    [Fact]
    public async Task Held_when_a_pc_connects()
    {
        using var t = new TestDb();
        t.Heartbeats.Forget(24);
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);   // PC 24 offline
        t.Heartbeats.Beat(24);
        await TickAsync(t);
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Held_when_perlu_dicek_is_cleared()
    {
        using var t = new TestDb();
        using (var db = t.Db()) { db.Pcs.Single(p => p.Id == 24).MarkNeedsCheck("layar"); db.SaveChanges(); }
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        await t.Control.MarkOkAsync(op, 24);
        await TickAsync(t);
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Not_held_while_someone_logs_in_or_pays_on_it()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234", (Vip, 300, TimeSpan.FromDays(1)));
        var op = await SetupAsync(t, 21, 22, 23);
        Assert.True((await t.Agents.LoginMemberAsync(24, "nanda", "1234")).Ok);   // saldo screen on PC 24
        await AddAsync(t, op, "Rizal");
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        await t.Agents.LeaveMemberHomeAsync(24);
        using (t.OpenPayments.Open(24))   // operator payment dialog for PC 24
        {
            await TickAsync(t);
            Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        }
        await TickAsync(t);
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    // ---------------- races ----------------

    [Fact]
    public async Task Two_free_pcs_one_person_holds_one_pc()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23, 24);
        await AddAsync(t, op, "Rizal");
        await t.Agents.LogoutAsync(21);
        await t.Agents.LogoutAsync(22);
        await Task.WhenAll(t.Ticker.TickOnceAsync(), t.Queue.TickOnceAsync(), t.Ticker.TickOnceAsync());
        using var db = t.Db();
        Assert.Single(db.QueueEntries.Where(e => e.Status == QueueStatus.Called));
        Assert.Equal(21, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task One_free_pc_two_people_only_the_first_gets_it()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23, 24);
        await AddAsync(t, op, "Rizal");
        await t.Agents.LogoutAsync(22);
        await Task.WhenAll(t.Ticker.TickOnceAsync(), t.Queue.AddAsync(op, "Andre", null, Vip, QueueSource.WalkIn), t.Queue.TickOnceAsync());
        Assert.Equal(22, Entry(t, "Rizal").PcId);
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Andre").Status);
    }

    [Fact]
    public async Task Database_refuses_one_pc_for_two_people()
    {
        using var t = new TestDb();
        var now = t.Time.GetUtcNow().UtcDateTime;
        using var db = t.Db();
        var a = new QueueEntry("A1", null, Vip, QueueSource.WalkIn, 1, now, 1);
        var b = new QueueEntry("B1", null, Vip, QueueSource.WalkIn, 2, now, 1);
        a.Call(22, now, 300);
        b.Call(22, now, 300);
        db.QueueEntries.AddRange(a, b);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ---------------- called: extend, skip, expire, arrive ----------------

    [Fact]
    public async Task Extend_once_then_expire_and_the_next_gets_the_same_pc()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");   // PC 24
        await AddAsync(t, op, "Andre");
        await t.Queue.ExtendAsync(op, rizal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.ExtendAsync(op, rizal));
        await TickAsync(t, 9 * 60);
        Assert.Equal(QueueStatus.Called, Entry(t, "Rizal").Status);   // 10 minutes in all
        await TickAsync(t, 60);
        Assert.Equal(QueueStatus.Missed, Entry(t, "Rizal").Status);
        Assert.Equal((QueueStatus.Called, (int?)24), (Entry(t, "Andre").Status, Entry(t, "Andre").PcId));
        Assert.Equal(300, Entry(t, "Andre").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));   // fresh timer
        Assert.False(Entry(t, "Andre").Extended);
    }

    [Fact]
    public async Task Skip_calls_the_next_on_the_same_pc_even_if_a_lower_pc_is_free()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");   // PC 24
        await AddAsync(t, op, "Andre");
        await t.Agents.LogoutAsync(21);               // PC 21 free (would be next by number)
        await t.Queue.SkipAsync(op, rizal);
        Assert.Equal(QueueStatus.Missed, Entry(t, "Rizal").Status);
        Assert.Equal(24, Entry(t, "Andre").PcId);
    }

    [Fact]
    public async Task Arrive_guards_again_and_a_session_on_that_pc_finishes_the_entry()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");   // PC 24
        await TickAsync(t, 200);
        Assert.Equal(24, await t.Queue.ArriveAsync(op, rizal));
        Assert.Equal(300, Entry(t, "Rizal").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Vip, 1, PcId: 24), 1_000_000);   // sales unlocked
        await TickAsync(t);
        Assert.Equal(QueueStatus.Done, Entry(t, "Rizal").Status);
        Assert.Equal("Rizal", t.Queue.Snapshot.DoneToday().Single().Name);
    }

    [Fact]
    public async Task Arrived_and_the_time_runs_out_is_terlewat()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");
        await t.Queue.ArriveAsync(op, rizal);
        await TickAsync(t, 301);
        Assert.Equal(QueueStatus.Missed, Entry(t, "Rizal").Status);
    }

    [Fact]
    public async Task Hold_timer_waits_while_the_payment_dialog_is_open_and_a_ticket_sale_restarts_it()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");
        await t.Queue.ArriveAsync(op, rizal);
        await TickAsync(t, 250);
        using (t.OpenPayments.Open(24))
            for (var i = 0; i < 120; i++) await TickAsync(t);   // 2 minutes with the dialog open
        Assert.Equal(50, Entry(t, "Rizal").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
        await t.Queue.RestartGuardAsync(24);
        Assert.Equal(300, Entry(t, "Rizal").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
    }

    // ---------------- release / re-hold / requeue / remove ----------------

    [Fact]
    public async Task Release_keeps_the_person_first_and_the_pc_is_not_held_until_used_or_hold_again()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");   // PC 24
        await AddAsync(t, op, "Andre");
        await t.Queue.ReleaseAsync(op, rizal);
        await TickAsync(t);
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
        Assert.Equal(["Rizal", "Andre"], t.Queue.Snapshot.Line(Vip).Select(i => i.Name));
        Assert.Contains(24, t.Queue.Snapshot.ReleasedPcIds);
        Assert.True((await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == 24).Released);

        await t.Queue.HoldAgainAsync(op, 24);
        Assert.Equal(24, Entry(t, "Rizal").PcId);
    }

    [Fact]
    public async Task Requeue_goes_to_the_end_and_remove_keeps_history()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        var rizal = await AddAsync(t, op, "Rizal");
        var andre = await AddAsync(t, op, "Andre");
        await AddAsync(t, op, "Siti");
        await t.Queue.SkipAsync(op, rizal);           // Andre gets PC 24
        await t.Queue.RequeueAsync(op, rizal);
        Assert.Equal(["Andre", "Siti", "Rizal"], t.Queue.Snapshot.Line(Vip).Select(i => i.Name));
        await t.Queue.RemoveAsync(op, Entry(t, "Siti").Id);
        Assert.Equal(QueueStatus.Removed, Entry(t, "Siti").Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.RemoveAsync(op, andre));   // called: no "Hapus"
    }

    // ---------------- PC trouble, restart, end of day ----------------

    [Fact]
    public async Task Pc_offline_during_hold_sends_the_person_back_to_the_front_not_terlewat()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Andre");               // PC 24 held for Andre
        await TickAsync(t, 31);                       // after the startup grace
        t.Heartbeats.Forget(24);
        await TickAsync(t);
        Assert.Equal((QueueStatus.Waiting, (int?)null), (Entry(t, "Andre").Status, Entry(t, "Andre").PcId));
        t.Heartbeats.Beat(24);
        await TickAsync(t);
        Assert.Equal(24, Entry(t, "Andre").PcId);    // back online: held again

        t.Live.MarkRestarting(24);
        await TickAsync(t);
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Andre").Status);
    }

    [Fact]
    public async Task After_a_restart_an_expired_hold_gets_a_fresh_one()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");               // PC 24, 5 minutes
        // The app is closed for 20 minutes, then started again (a new QueueService, same database).
        t.Time.Advance(TimeSpan.FromMinutes(20));
        var restarted = new QueueService(t.Factory, t.Time, t.WriteLock, t.Heartbeats, t.Live, t.OpenPayments, t.Agents);
        await restarted.TickOnceAsync();
        var e = Entry(t, "Rizal");
        Assert.Equal(QueueStatus.Called, e.Status);
        Assert.Equal(300, e.SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
        // PCs connect again only some seconds later: not sent back meanwhile.
        t.Heartbeats.Forget(24);
        t.Time.Advance(TimeSpan.FromSeconds(10));
        await restarted.TickOnceAsync();
        Assert.Equal(QueueStatus.Called, Entry(t, "Rizal").Status);
        // Still not connected after the startup grace: back to the front.
        t.Time.Advance(TimeSpan.FromSeconds(25));
        await restarted.TickOnceAsync();
        Assert.Equal(QueueStatus.Waiting, Entry(t, "Rizal").Status);
    }

    [Fact]
    public async Task Queue_is_cleared_after_the_business_day()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");               // called, PC 24
        await AddAsync(t, op, "Andre");               // waiting
        t.Time.Advance(TimeSpan.FromHours(14) + TimeSpan.FromMinutes(1));   // 10:00 -> 00:01 WIB next day
        await t.Ticker.TickOnceAsync();
        Assert.Equal(QueueStatus.Removed, Entry(t, "Rizal").Status);
        Assert.Equal(QueueStatus.Removed, Entry(t, "Andre").Status);
        Assert.Empty(t.Queue.Snapshot.Items);
        using var db = t.Db();
        Assert.Equal(2, db.QueueEntries.Count());   // history kept
    }

    // ---------------- held PC refuses logins on the server ----------------

    [Fact]
    public async Task Called_pc_refuses_ticket_member_registration_and_direct_sale_until_arrived()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234", (Vip, 300, TimeSpan.FromDays(1)));
        var op = await SetupAsync(t, 21, 22, 23);
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, Vip, 1), 1_000_000);
        var rizal = await AddAsync(t, op, "Rizal");   // PC 24

        Assert.Equal(QueueService.HeldText, (await t.Agents.LoginTicketAsync(24, sale.Ticket!.Code, sale.Ticket.Pin)).Error);
        Assert.Equal(QueueService.HeldText, (await t.Agents.LoginMemberAsync(24, "nanda", "1234")).Error);
        Assert.Equal(QueueService.HeldText, (await t.Agents.RequestRegisterAsync(24, new RegisterRequest("baru01", "1234", "1234", 10, PayMethod.Cash))).Error);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Vip, 1, PcId: 24), 1_000_000));
        Assert.DoesNotContain(await t.Control.MoveTargetsAsync(21), m => m.PcId == 24);
        Assert.Equal(PcScreen.Held, (await t.Agents.GetStateAsync(24)).Screen);

        await t.Queue.ArriveAsync(op, rizal);
        Assert.Equal(PcScreen.Locked, (await t.Agents.GetStateAsync(24)).Screen);   // normal lock screen again
        Assert.True((await t.Agents.LoginTicketAsync(24, sale.Ticket.Code, sale.Ticket.Pin)).Ok);
        await TickAsync(t);
        Assert.Equal(QueueStatus.Done, Entry(t, "Rizal").Status);
    }

    // ---------------- screens ----------------

    [Fact]
    public async Task Tv_data_never_has_phone_numbers()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal", phone: "081200001111");   // called
        await AddAsync(t, op, "Siti", phone: "081299998888");    // waiting
        var tv = t.Queue.Snapshot.Tv();
        var json = System.Text.Json.JsonSerializer.Serialize(tv);
        Assert.DoesNotContain("0812", json);
        var vip = tv.Single(c => c.ClassName == "VIP");
        Assert.Equal(("RIZAL", 24), (vip.Called.Single().Name, vip.Called.Single().PcNumber));
        Assert.Equal(new TvWaiting(2, "SITI"), vip.Waiting.Single());
        Assert.Equal(0, vip.FreePcs);
        Assert.Equal("Paket 100 Jam Regular Rp600.000 · Hemat Rp200.000 · Khusus member", await t.Queue.TvPromoAsync());
    }

    [Fact]
    public async Task Dashboard_card_shows_the_hold_and_it_is_not_counted_as_kosong()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");
        var cards = await t.Dashboard.GetCardsAsync();
        var held = cards.Single(c => c.PcId == 24);
        Assert.Equal(("Rizal", "Ditahan"), (held.Hold!.Name, held.Flag));
        Assert.False(PcFilter.Matches(held, PcStatus.Kosong, null, null));
        Assert.True(PcFilter.Matches(held, null, null, null));
    }

    [Fact]
    public async Task Hold_length_setting_is_for_the_next_holds_and_logged()
    {
        using var t = new TestDb();
        var op = await SetupAsync(t, 21, 22, 23);
        await AddAsync(t, op, "Rizal");               // 5 minutes
        await t.Queue.SetHoldSecondsAsync(op, 600);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Queue.SetHoldSecondsAsync(op, 120));
        Assert.Equal(300, Entry(t, "Rizal").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
        await t.Agents.LogoutAsync(21);
        await AddAsync(t, op, "Andre");               // PC 21, 10 minutes
        Assert.Equal(600, Entry(t, "Andre").SecondsLeft(t.Time.GetUtcNow().UtcDateTime));
        using var db = t.Db();
        Assert.Contains(db.AuditLogs, a => a.Action == AuditActions.SettingChanged && a.Detail!.Contains("5 menit -> 10 menit"));
    }
}
