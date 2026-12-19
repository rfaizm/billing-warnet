using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Warnet.Core;

namespace Warnet.Infrastructure;

// Stops any change or delete of AuditLog rows before they reach the database.
// Adding new rows is fine. (Later also LedgerEntry, CashMovement.)
public sealed class AppendOnlyGuard : SaveChangesInterceptor
{
    public static readonly AppendOnlyGuard Instance = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
    {
        Check(e.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Check(e.Context);
        return ValueTask.FromResult(result);
    }

    private static void Check(DbContext? db)
    {
        if (db is null) return;
        var bad = db.ChangeTracker.Entries<AuditLog>()
            .Any(x => x.State is EntityState.Modified or EntityState.Deleted);
        if (bad) throw new InvalidOperationException("AuditLog is append-only: rows cannot be changed or deleted.");
    }
}
