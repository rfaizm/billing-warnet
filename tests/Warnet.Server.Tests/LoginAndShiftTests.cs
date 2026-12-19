using Microsoft.EntityFrameworkCore;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class LoginAndShiftTests
{
    [Fact]
    public async Task Login_ok_with_right_password()
    {
        using var t = new TestDb();
        var op = await t.Operators.LoginAsync("Budi ", "1234");

        Assert.NotNull(op);
        Assert.Equal("Budi", op.DisplayName);
        using var db = t.Db();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.LoginOk));
    }

    [Theory]
    [InlineData("budi", "salah")]   // wrong password
    [InlineData("tono", "1234")]    // unknown user
    public async Task Login_fails_and_is_audited(string user, string password)
    {
        using var t = new TestDb();
        Assert.Null(await t.Operators.LoginAsync(user, password));

        using var db = t.Db();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.LoginFailed));
    }

    [Fact]
    public async Task No_open_shift_needs_buka_shift_and_prefill_is_zero()
    {
        using var t = new TestDb();
        var route = await t.Shifts.GetLoginRouteAsync(t.IdOf("budi"));
        var suggestion = await t.Shifts.GetOpeningSuggestionAsync();

        Assert.Equal(AfterLogin.OpenNewShift, route.Next);
        Assert.Equal(0, suggestion.Amount);
        Assert.Null(suggestion.LastClosedBy);
    }

    // Andi's shift was closed with Rp250.000 counted in the drawer.
    private static async Task AddClosedShiftOfAndi(TestDb t)
    {
        using var db = t.Db();
        var old = Shift.Open(t.IdOf("andi"), 100_000, t.Time.GetUtcNow().UtcDateTime);
        old.Close(countedCash: 250_000, expectedCash: 250_000, t.Time.GetUtcNow().UtcDateTime.AddHours(8));
        db.Shifts.Add(old);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Prefill_is_counted_cash_of_last_closed_shift()
    {
        using var t = new TestDb();
        await AddClosedShiftOfAndi(t);

        var suggestion = await t.Shifts.GetOpeningSuggestionAsync();
        Assert.Equal(250_000, suggestion.Amount);
        Assert.Equal("Andi", suggestion.LastClosedBy);
    }

    [Theory]
    [InlineData(250_000, 0)]  // same as last count -> no note
    [InlineData(240_000, 1)]  // different -> written to audit log
    public async Task Amount_different_from_last_count_is_audited(long amount, int expectedNotes)
    {
        using var t = new TestDb();
        await AddClosedShiftOfAndi(t);
        await t.Shifts.OpenAsync(t.IdOf("budi"), amount, zeroConfirmed: false);

        using var db = t.Db();
        Assert.Equal(expectedNotes, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.OpeningCashDiffers));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.ShiftOpened));
    }

    [Fact]
    public async Task Same_operator_continues_own_shift()
    {
        using var t = new TestDb();
        var budi = t.IdOf("budi");
        await t.Shifts.OpenAsync(budi, 200_000, zeroConfirmed: false);

        var route = await t.Shifts.GetLoginRouteAsync(budi);

        Assert.Equal(AfterLogin.ContinueShift, route.Next);
        using var db = t.Db();
        Assert.Equal(1, await db.Shifts.CountAsync());
    }

    [Fact]
    public async Task Other_operator_is_blocked_and_no_new_shift_is_made()
    {
        using var t = new TestDb();
        await t.Shifts.OpenAsync(t.IdOf("budi"), 200_000, zeroConfirmed: false);

        var route = await t.Shifts.GetLoginRouteAsync(t.IdOf("andi"));
        Assert.Equal(AfterLogin.BlockedByOtherShift, route.Next);
        Assert.Equal("Budi", route.OpenShiftOwnerName);

        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Shifts.OpenAsync(t.IdOf("andi"), 100_000, false));
        using var db = t.Db();
        Assert.Equal(1, await db.Shifts.CountAsync());
    }

    [Fact]
    public async Task Zero_opening_cash_needs_confirmation()
    {
        using var t = new TestDb();
        var budi = t.IdOf("budi");

        var first = await t.Shifts.OpenAsync(budi, 0, zeroConfirmed: false);
        Assert.True(first.NeedsZeroConfirmation);
        Assert.Null(await t.Shifts.GetOpenShiftAsync());

        var second = await t.Shifts.OpenAsync(budi, 0, zeroConfirmed: true);
        Assert.NotNull(second.Shift);
    }
}
