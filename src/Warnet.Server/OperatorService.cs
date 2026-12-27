using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Login, password checks, lock / unlock, close app. Every step writes the audit log.
public sealed class OperatorService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    private static readonly PasswordHasher<Operator> Hasher = new();

    // Turn a plain password into a safe hash (for saving in the database).
    public static string HashPassword(string password) => Hasher.HashPassword(null!, password);

    private static bool PasswordMatches(Operator op, string password) =>
        Hasher.VerifyHashedPassword(op, op.PasswordHash, password) != PasswordVerificationResult.Failed;

    // Returns the operator when username + password are correct, otherwise null.
    // No lockout: wrong tries are only written to the audit log.
    public async Task<Operator?> LoginAsync(string username, string password)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var name = (username ?? "").Trim().ToLowerInvariant();
        var op = await db.Operators.SingleOrDefaultAsync(o => o.Username == name && o.IsActive);

        if (op is null || !PasswordMatches(op, password ?? ""))
        {
            Add(db, op?.Id, AuditActions.LoginFailed, $"username={name}");
            await db.SaveChangesAsync();
            return null;
        }

        Add(db, op.Id, AuditActions.LoginOk);
        await db.SaveChangesAsync();
        return op;
    }

    // Alur 11: a deactivated account with the RIGHT password gets its own message ("Akun ini sudah nonaktif").
    // A wrong password keeps the normal message (no hint whether the account exists).
    public async Task<bool> IsInactiveAccountAsync(string username, string password)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var name = (username ?? "").Trim().ToLowerInvariant();
        var op = await db.Operators.SingleOrDefaultAsync(o => o.Username == name && !o.IsActive);
        return op is not null && PasswordMatches(op, password ?? "");
    }

    // Lock the screen (button "Kunci layar" or 10 minutes idle).
    public async Task LockAsync(OperatorSession session, string reason)
    {
        if (session.Operator is null || session.IsLocked) return;
        session.SetLocked(true);
        await AuditAsync(session.Operator.Id, AuditActions.Locked, reason);
    }

    // Unlock only with the password of the operator who is logged in.
    public async Task<bool> TryUnlockAsync(OperatorSession session, string password)
    {
        var op = session.Operator ?? throw new InvalidOperationException("Nobody is logged in.");
        var ok = PasswordMatches(op, password ?? "");
        await AuditAsync(op.Id, ok ? AuditActions.Unlocked : AuditActions.UnlockFailed);
        if (ok) session.SetLocked(false);
        return ok;
    }

    // Check the password before the app is closed. The shift stays open.
    // If nobody is logged in (login screen), any active operator may close it with username + password.
    public async Task<bool> TryCloseAppAsync(OperatorSession session, string? username, string password)
    {
        Operator? op = session.Operator;
        if (op is null)
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var name = (username ?? "").Trim().ToLowerInvariant();
            op = await db.Operators.SingleOrDefaultAsync(o => o.Username == name && o.IsActive);
        }

        if (op is null || !PasswordMatches(op, password ?? "")) return false;
        await AuditAsync(op.Id, AuditActions.AppClosed, session.Shift is null ? "no open shift" : $"shift {session.Shift.Id} stays open");
        return true;
    }

    public async Task AuditAsync(int? operatorId, string action, string? detail = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        Add(db, operatorId, action, detail);
        await db.SaveChangesAsync();
    }

    private void Add(WarnetDbContext db, int? operatorId, string action, string? detail = null) =>
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, operatorId, action, detail));
}
