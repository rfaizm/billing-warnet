using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;

namespace Warnet.Infrastructure;

/// <summary>Create the first operator and check logins (TRD section 7.2).</summary>
public sealed class OperatorAccounts(IDbContextFactory<WarnetDbContext> dbFactory)
{
    public const int MinPasswordLength = 6;

    private readonly PasswordHasher<OperatorAccount> _hasher = new();

    /// <summary>False on the very first run: the app must show the setup wizard.</summary>
    public async Task<bool> AnyExistsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Operators.AnyAsync();
    }

    /// <summary>First-run wizard. Only works while there are no operators at all.</summary>
    public async Task<OperatorAccount> CreateFirstAsync(string name, string username, string password)
    {
        name = name.Trim();
        username = username.Trim().ToLowerInvariant();
        if (name.Length == 0) throw new ArgumentException("Name is required.", nameof(name));
        if (username.Length == 0) throw new ArgumentException("Username is required.", nameof(username));
        if (password.Length < MinPasswordLength)
            throw new ArgumentException($"Password needs at least {MinPasswordLength} characters.", nameof(password));

        await using var db = await dbFactory.CreateDbContextAsync();
        // Stops the wizard from being used again to add a second admin.
        if (await db.Operators.AnyAsync())
            throw new InvalidOperationException("The first operator already exists.");

        var account = new OperatorAccount(name, username, "", OperatorRole.Admin);
        account.ReplacePasswordHash(_hasher.HashPassword(account, password));
        db.Operators.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    /// <summary>Returns the operator if username and password are right, otherwise null.</summary>
    // ponytail: no login rate limit yet (TRD section 17). Add a short delay after failed tries when the LAN API exposes login.
    public async Task<OperatorAccount?> LoginAsync(string username, string password)
    {
        username = username.Trim().ToLowerInvariant();
        await using var db = await dbFactory.CreateDbContextAsync();
        var account = await db.Operators.SingleOrDefaultAsync(o => o.Username == username);
        if (account is null) return null;

        var result = _hasher.VerifyHashedPassword(account, account.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed) return null;

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            account.ReplacePasswordHash(_hasher.HashPassword(account, password));
            await db.SaveChangesAsync();
        }
        return account;
    }
}
