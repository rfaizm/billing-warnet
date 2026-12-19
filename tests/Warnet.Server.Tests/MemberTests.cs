using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class MemberTests
{
    private const int Regular = 1, Premium = 2;
    private const int Pc03 = 3, Pc04 = 4;

    private static async Task<int> MemberCountAsync(TestDb t)
    {
        using var db = t.Db();
        return await db.Members.CountAsync();
    }

    // ---------- registration: account only after payment ----------

    [Fact]
    public async Task Register_qris_creates_account_only_after_payment_and_starts_session()
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();

        var r = await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("Budi99", "rahasia", "rahasia", 10, PayMethod.Qris));
        Assert.True(r.Ok, r.Error);
        Assert.Equal(0, await MemberCountAsync(t));                       // not yet: only after payment

        // The name is reserved while the QR is open.
        var other = await t.Agents.RequestRegisterAsync(Pc04, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Cash));
        Assert.Equal("Username sudah dipakai. Pilih yang lain.", other.Error);

        await t.Sales.SimulateQrisPaidAsync(r.Qris!.PaymentId, "");

        using var db = t.Db();
        var member = await db.Members.SingleAsync();
        Assert.Equal("budi99", member.Username);
        Assert.Equal(600, (await db.HourBatches.SingleAsync(b => b.MemberId == member.Id)).MinutesBalance);
        Assert.Null((await db.Payments.SingleAsync(p => p.Id == r.Qris.PaymentId)).PasswordHash); // hash not kept on the payment
        Assert.Equal(LedgerSource.BillingQris, (await db.LedgerEntries.SingleAsync()).Source);
        var state = await t.Agents.GetStateAsync(Pc03);
        Assert.Equal(PcScreen.Playing, state.Screen);
        Assert.Equal("budi99", state.Member!.Username);
    }

    [Fact]
    public async Task Register_qris_expired_creates_nothing_and_frees_the_name()
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();
        var r = await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Qris));

        t.Time.Advance(TimeSpan.FromMinutes(12)); // QR lives 10 minutes (+1 minute check)
        await t.Sales.CheckQrisAsync(r.Qris!.PaymentId, "");

        Assert.Equal(0, await MemberCountAsync(t));
        var again = await t.Agents.RequestRegisterAsync(Pc04, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Cash));
        Assert.True(again.Ok, again.Error);
    }

    [Fact]
    public async Task Register_cash_terima_creates_member_and_session()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var r = await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("budi99", "1234", "1234", 100, PayMethod.Cash));
        Assert.Equal(600_000, r.Order!.Amount);
        var line = (await t.Orders.ListOpenAsync()).Single();
        Assert.Equal((OrderKind.MemberRegister, "budi99"), (line.Kind, line.MemberName));

        await t.Sales.AcceptOrderAsync(op, line.Id, 600_000);

        using var db = t.Db();
        var member = await db.Members.SingleAsync();
        var batch = await db.HourBatches.SingleAsync(b => b.MemberId == member.Id);
        Assert.Equal(6000, batch.MinutesBalance);
        Assert.Equal(t.Time.GetUtcNow().UtcDateTime.AddDays(30), batch.ExpiresAtUtc);
        Assert.Equal(LedgerSource.BillingCash, (await db.LedgerEntries.SingleAsync()).Source);
        Assert.Null((await db.PendingOrders.SingleAsync()).PasswordHash);
        Assert.Equal(PcScreen.Playing, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Register_cash_tolak_creates_nothing_and_frees_the_name()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Cash));
        await t.Orders.RejectAsync(op, (await t.Orders.ListOpenAsync()).Single().Id, "tidak jadi");

        Assert.Equal(0, await MemberCountAsync(t));
        Assert.True((await t.Agents.RequestRegisterAsync(Pc04, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Cash))).Ok);
    }

    [Theory]
    [InlineData("ab", "1234", "1234", 10, "Username 3–20")]
    [InlineData("budi99", "123", "123", 10, "minimal 4")]
    [InlineData("budi99", "1234", "4321", 10, "tidak sama")]
    [InlineData("budi99", "1234", "1234", 5, "10 Jam atau 100 Jam")]
    public async Task Register_form_errors(string user, string pw, string repeat, int hours, string error)
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();
        var r = await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest(user, pw, repeat, hours, PayMethod.Cash));
        Assert.False(r.Ok);
        Assert.Contains(error, r.Error);
    }

    [Fact]
    public async Task Existing_username_cannot_register()
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();
        t.AddMember("nanda", "1234");
        var r = await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("NANDA", "1234", "1234", 10, PayMethod.Cash));
        Assert.Equal("Username sudah dipakai. Pilih yang lain.", r.Error);
    }

    // ---------- login ----------

    [Fact]
    public async Task Login_is_not_case_sensitive_and_shows_saldo_screen()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234", (Regular, 200, TimeSpan.FromHours(30)), (Regular, 3720, TimeSpan.FromDays(18)), (Premium, 120, TimeSpan.FromHours(10)));

        Assert.True((await t.Agents.LoginMemberAsync(Pc03, " Nanda ", "1234")).Ok);

        var s = await t.Agents.GetStateAsync(Pc03);
        Assert.Equal(PcScreen.MemberHome, s.Screen);
        Assert.Equal(3920, s.Member!.ClassMinutes);                   // Regular only
        Assert.True(s.Member.Batches[0].UsedFirst);                   // soonest expiry is used first
        Assert.Equal(200, s.Member.Batches[0].MinutesLeft);
        Assert.False(s.Member.Batches[1].UsedFirst);
        Assert.Equal(new ClassBalanceDto("Premium", 120), s.Member.OtherClasses.Single());
        Assert.Equal("PROMO · Paket 100 Jam Regular Rp600.000 · khusus member", s.Promo);
    }

    [Fact]
    public async Task Five_wrong_logins_lock_the_pc_for_60_seconds()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234");

        Assert.Equal("Username atau password salah. (1/5)", (await t.Agents.LoginMemberAsync(Pc03, "nanda", "x")).Error);
        for (var i = 0; i < 3; i++) await t.Agents.LoginMemberAsync(Pc03, "nanda", "x");
        Assert.Equal("Username atau password salah. (5/5) Tunggu 60 detik.", (await t.Agents.LoginMemberAsync(Pc03, "nanda", "x")).Error);

        Assert.Contains("Coba lagi dalam 60 detik", (await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234")).Error);
        t.Time.Advance(TimeSpan.FromSeconds(60));
        Assert.True((await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234")).Ok);
    }

    [Fact]
    public async Task Second_pc_is_rejected_and_first_pc_keeps_playing()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234", (Regular, 300, TimeSpan.FromDays(2)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        Assert.True((await t.Agents.StartMemberSessionAsync(Pc03)).Ok);

        var second = await t.Agents.LoginMemberAsync(Pc04, "nanda", "1234");
        Assert.Equal("Akun sedang dipakai di PC 03. Keluar dulu di sana.", second.Error);
        Assert.Equal(PcScreen.Playing, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Two_pcs_pressing_mulai_main_only_one_wins()
    {
        using var t = new TestDb();
        t.AddMember("nanda", "1234", (Regular, 300, TimeSpan.FromDays(2)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        await t.Agents.LoginMemberAsync(Pc04, "nanda", "1234");      // both on the saldo screen

        var results = await Task.WhenAll(t.Agents.StartMemberSessionAsync(Pc03), t.Agents.StartMemberSessionAsync(Pc04));

        Assert.Single(results, r => r.Ok);
        Assert.Contains("Akun sedang dipakai", results.Single(r => !r.Ok).Error);
    }

    [Fact]
    public async Task Database_refuses_two_running_sessions_for_one_member()
    {
        using var t = new TestDb();
        var id = t.AddMember("nanda", "1234");
        using var db = t.Db();
        var now = t.Time.GetUtcNow().UtcDateTime;
        db.Sessions.Add(PcSession.StartWithMember(Pc03, id, now));
        db.Sessions.Add(PcSession.StartWithMember(Pc04, id, now));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ---------- password ----------

    [Fact]
    public async Task Operator_reset_must_change_then_new_password_works()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var id = t.AddMember("sari", "1234", (Regular, 300, TimeSpan.FromDays(2)));

        var temp = await t.Members.ResetPasswordAsync(op, id);
        Assert.Matches("^[0-9]{4}$", temp);
        using (var db = t.Db())
        {
            var audit = await db.AuditLogs.SingleAsync(a => a.Action == AuditActions.MemberPasswordReset);
            Assert.DoesNotContain(temp, audit.Detail);                 // never the password in the log
        }

        Assert.True((await t.Agents.LoginMemberAsync(Pc03, "sari", temp)).Ok);
        Assert.True((await t.Agents.GetStateAsync(Pc03)).Member!.MustChangePassword);
        Assert.Equal("Ganti password dulu.", (await t.Agents.StartMemberSessionAsync(Pc03)).Error);

        Assert.Equal("Password dan ulangi password tidak sama.",
            (await t.Agents.ChangeMemberPasswordAsync(Pc03, new ChangePasswordRequest("5678", "5679"))).Error);
        Assert.True((await t.Agents.ChangeMemberPasswordAsync(Pc03, new ChangePasswordRequest("5678", "5678"))).Ok);
        Assert.True((await t.Agents.StartMemberSessionAsync(Pc03)).Ok);

        await t.Agents.LogoutAsync(Pc03);
        Assert.True((await t.Agents.LoginMemberAsync(Pc04, "sari", "5678")).Ok);
    }

    // ---------- time ----------

    [Fact]
    public async Task Soonest_expiring_batch_is_used_first_and_logout_keeps_the_rest()
    {
        using var t = new TestDb();
        var id = t.AddMember("nanda", "1234", (Regular, 200, TimeSpan.FromHours(30)), (Regular, 3720, TimeSpan.FromDays(18)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        await t.Agents.StartMemberSessionAsync(Pc03);

        t.Time.Advance(TimeSpan.FromMinutes(60));
        await t.Ticker.TickOnceAsync();
        await t.Agents.LogoutAsync(Pc03);

        using var db = t.Db();
        var b = await db.HourBatches.Where(x => x.MemberId == id).OrderBy(x => x.ExpiresAtUtc).ToListAsync();
        Assert.Equal(140, b[0].MinutesBalance);
        Assert.Equal(3720, b[1].MinutesBalance);
        Assert.Equal(PcScreen.Locked, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Batch_expiring_mid_session_goes_to_zero_and_session_continues()
    {
        using var t = new TestDb();
        var id = t.AddMember("nanda", "1234", (Regular, 200, TimeSpan.FromMinutes(30)), (Regular, 600, TimeSpan.FromDays(2)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        await t.Agents.StartMemberSessionAsync(Pc03);

        for (var i = 0; i < 31; i++)                                // the real ticker runs every second
        {
            t.Time.Advance(TimeSpan.FromMinutes(1));
            await t.Ticker.TickOnceAsync();
        }

        using var db = t.Db();
        var b = await db.HourBatches.Where(x => x.MemberId == id).OrderBy(x => x.ExpiresAtUtc).ToListAsync();
        Assert.Equal(0, b[0].MinutesBalance);                       // expired at minute 30: the rest is lost
        Assert.Equal(598, b[1].MinutesBalance);                     // minutes 30 and 31 came from the next batch
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.BatchExpired));
        Assert.Equal(0, await db.LedgerEntries.CountAsync());          // not income
        Assert.Equal(PcScreen.Playing, (await t.Agents.GetStateAsync(Pc03)).Screen);
    }

    [Fact]
    public async Task Member_buys_100_hours_while_playing_and_time_goes_up()
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();
        t.AddMember("nanda", "1234", (Regular, 30, TimeSpan.FromDays(2)));
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        await t.Agents.StartMemberSessionAsync(Pc03);

        var buy = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(100, PayMethod.Qris));
        Assert.True(buy.Ok, buy.Error);
        Assert.Equal(600_000, buy.Qris!.Amount);
        await t.Sales.SimulateQrisPaidAsync(buy.Qris.PaymentId, "");

        Assert.Equal((30 + 6000) * 60, (await t.Agents.GetStateAsync(Pc03)).SecondsLeft);
    }

    [Fact]
    public async Task Member_buys_on_saldo_screen_with_cash_then_can_start()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.AddMember("nanda", "1234");
        await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234");
        Assert.Contains("Saldo Regular kamu 0", (await t.Agents.StartMemberSessionAsync(Pc03)).Error);

        var buy = await t.Agents.RequestPurchaseAsync(Pc03, new PurchaseRequest(5, PayMethod.Cash));
        var line = (await t.Orders.ListOpenAsync()).Single();
        Assert.Equal((OrderKind.MemberBuy, "nanda"), (line.Kind, line.MemberName));
        await t.Sales.AcceptOrderAsync(op, line.Id, buy.Order!.Amount);

        Assert.Equal(300, (await t.Agents.GetStateAsync(Pc03)).Member!.ClassMinutes);
        Assert.True((await t.Agents.StartMemberSessionAsync(Pc03)).Ok);
    }

    // ---------- feature switch ----------

    [Fact]
    public async Task Feature_cannot_be_switched_off_while_members_have_hours()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.AddMember("nanda", "1234", (Regular, 30, TimeSpan.FromDays(2)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Members.SetFeatureAsync(op, false));
    }

    [Fact]
    public async Task Feature_off_rejects_member_login_and_register()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.AddMember("nanda", "1234");                                // no hours
        await t.Members.SetFeatureAsync(op, false);

        Assert.Equal("Fitur member sedang dimatikan.", (await t.Agents.LoginMemberAsync(Pc03, "nanda", "1234")).Error);
        Assert.Equal("Fitur member sedang dimatikan.",
            (await t.Agents.RequestRegisterAsync(Pc03, new RegisterRequest("budi99", "1234", "1234", 10, PayMethod.Cash))).Error);
        var s = await t.Agents.GetStateAsync(Pc03);
        Assert.False(s.MemberFeature);
        Assert.Null(s.Promo);
        Assert.Equal(1, await MemberCountAsync(t));                    // accounts are kept
    }

    // ---------- counter ----------

    [Fact]
    public async Task Operator_sells_package_and_new_member_at_counter()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var id = t.AddMember("nanda", "1234");

        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.MemberBuy, Regular, 100, MemberId: id), 600_000);
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.MemberRegister, Premium, 10, Username: "sari", Password: "1234"), 85_000);

        var rows = await t.Members.ListAsync();
        Assert.Equal(6000, rows.Single(r => r.Username == "nanda").MinutesByClass[SeatClass.Regular]);
        Assert.Equal(600, rows.Single(r => r.Username == "sari").MinutesByClass[SeatClass.Premium]);
        Assert.True((await t.Agents.LoginMemberAsync(Pc03, "sari", "1234")).Ok);
    }
}
