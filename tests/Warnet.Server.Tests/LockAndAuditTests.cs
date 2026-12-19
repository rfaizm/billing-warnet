using Microsoft.EntityFrameworkCore;
using Warnet.Core;

namespace Warnet.Server.Tests;

public class LockAndAuditTests
{
    private static async Task<OperatorSession> BudiLoggedIn(TestDb t)
    {
        var session = new OperatorSession(t.Time);
        session.SignIn((await t.Operators.LoginAsync("budi", "1234"))!, null);
        return session;
    }

    [Fact]
    public async Task Unlock_only_with_same_operators_password()
    {
        using var t = new TestDb();
        var session = await BudiLoggedIn(t);
        await t.Operators.LockAsync(session, "manual");

        Assert.False(await t.Operators.TryUnlockAsync(session, "salah"));
        Assert.True(session.IsLocked);

        Assert.True(await t.Operators.TryUnlockAsync(session, "1234"));
        Assert.False(session.IsLocked);

        using var db = t.Db();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.UnlockFailed));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.Unlocked));
    }

    [Fact]
    public async Task Auto_lock_after_10_minutes_idle_not_at_9_59()
    {
        using var t = new TestDb();
        var session = await BudiLoggedIn(t);

        t.Time.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.False(session.ShouldAutoLock);

        t.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(session.ShouldAutoLock);
    }

    [Fact]
    public async Task Close_app_needs_password_and_is_audited()
    {
        using var t = new TestDb();
        var session = await BudiLoggedIn(t);

        Assert.False(await t.Operators.TryCloseAppAsync(session, null, "salah"));
        Assert.True(await t.Operators.TryCloseAppAsync(session, null, "1234"));

        using var db = t.Db();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == AuditActions.AppClosed));
    }

    [Fact]
    public async Task AuditLog_cannot_be_updated()
    {
        using var t = new TestDb();
        await t.Operators.AuditAsync(null, "Test");

        using var db = t.Db();
        var row = await db.AuditLogs.FirstAsync();
        db.Entry(row).Property(a => a.Action).CurrentValue = "Changed";

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AuditLog_cannot_be_deleted()
    {
        using var t = new TestDb();
        await t.Operators.AuditAsync(null, "Test");

        using var db = t.Db();
        db.AuditLogs.Remove(await db.AuditLogs.FirstAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
