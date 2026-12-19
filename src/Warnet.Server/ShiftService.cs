using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Where to go after login, and who owns the open shift.
public sealed record LoginRoute(AfterLogin Next, Shift? OpenShift, string? OpenShiftOwnerName);

// Suggested "Kas awal": the money counted when the last shift was closed.
public sealed record OpeningCashSuggestion(long Amount, string? LastClosedBy, DateTime? LastClosedAtUtc);

// NeedsZeroConfirmation = amount is Rp0, ask "Yakin kas awal Rp0?" first.
public sealed record OpenShiftResult(bool NeedsZeroConfirmation, Shift? Shift);

public sealed class ShiftService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    public async Task<Shift?> GetOpenShiftAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Shifts.SingleOrDefaultAsync(s => s.ClosedAtUtc == null);
    }

    // After a correct password: open a new shift, continue own shift, or blocked.
    public async Task<LoginRoute> GetLoginRouteAsync(int operatorId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var open = await db.Shifts.SingleOrDefaultAsync(s => s.ClosedAtUtc == null);
        var owner = open is null ? null
            : await db.Operators.Where(o => o.Id == open.OperatorId).Select(o => o.DisplayName).SingleAsync();
        return new LoginRoute(ShiftRules.Decide(open, operatorId), open, owner);
    }

    // Prefill for "Kas awal". No closed shift yet -> Rp0.
    public async Task<OpeningCashSuggestion> GetOpeningSuggestionAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var last = await db.Shifts
            .Where(s => s.ClosedAtUtc != null)
            .OrderByDescending(s => s.ClosedAtUtc)
            .Select(s => new { s.CountedCash, s.ClosedAtUtc, s.OperatorId })
            .FirstOrDefaultAsync();
        if (last is null) return new OpeningCashSuggestion(0, null, null);

        var name = await db.Operators.Where(o => o.Id == last.OperatorId).Select(o => o.DisplayName).SingleAsync();
        return new OpeningCashSuggestion(last.CountedCash ?? 0, name, last.ClosedAtUtc);
    }

    // "Buka Shift". Rp0 needs zeroConfirmed = true. A different amount than the last
    // shift's counted cash is allowed, but the difference is written to the audit log.
    public async Task<OpenShiftResult> OpenAsync(int operatorId, long openingCash, bool zeroConfirmed)
    {
        if (openingCash == 0 && !zeroConfirmed) return new OpenShiftResult(true, null);

        var suggestion = await GetOpeningSuggestionAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.Shifts.AnyAsync(s => s.ClosedAtUtc == null))
            throw new InvalidOperationException("Masih ada shift yang terbuka.");

        var now = time.GetUtcNow().UtcDateTime;
        var shift = Shift.Open(operatorId, openingCash, now);
        db.Shifts.Add(shift);

        if (suggestion.LastClosedBy is not null && openingCash != suggestion.Amount)
            db.AuditLogs.Add(new AuditLog(now, operatorId, AuditActions.OpeningCashDiffers,
                $"kas awal {openingCash}, hitungan shift terakhir {suggestion.Amount}, selisih {openingCash - suggestion.Amount}"));
        db.AuditLogs.Add(new AuditLog(now, operatorId, AuditActions.ShiftOpened, $"kas awal {openingCash}"));

        await db.SaveChangesAsync();
        return new OpenShiftResult(false, shift);
    }
}
