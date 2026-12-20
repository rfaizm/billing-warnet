using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// The 6-digit owner PIN (stored as a hash in Settings). Used to unlock owner pages and to cancel transactions.
// Every try is written to the audit log (never the PIN). No lockout; wrong tries are counted on the open shift.
public sealed class OwnerPinService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    private static readonly PasswordHasher<object> Hasher = new();

    public static bool IsValidPin(string? pin) => pin is { Length: 6 } && pin.All(char.IsDigit);

    // Set / change the PIN (first-time setup comes in Alur 11).
    public async Task SetAsync(string pin)
    {
        if (!IsValidPin(pin)) throw new InvalidOperationException("PIN owner harus 6 angka.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var hash = Hasher.HashPassword(null!, pin);
        var row = await db.Settings.SingleOrDefaultAsync(s => s.Key == Setting.OwnerPinHash);
        if (row is null) db.Settings.Add(new Setting(Setting.OwnerPinHash, hash));
        else row.Set(hash);
        await db.SaveChangesAsync();
    }

    // what = what the PIN is for, e.g. "buka Laporan", "batalkan T013".
    public async Task<bool> VerifyAsync(OperatorSession op, string? pin, string what)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var hash = await db.Settings.Where(s => s.Key == Setting.OwnerPinHash).Select(s => s.Value).SingleOrDefaultAsync();
        var ok = hash is not null && IsValidPin(pin)
            && Hasher.VerifyHashedPassword(null!, hash, pin!) != PasswordVerificationResult.Failed;

        var now = time.GetUtcNow().UtcDateTime;
        db.AuditLogs.Add(new AuditLog(now, op.Operator?.Id, ok ? AuditActions.OwnerPinOk : AuditActions.OwnerPinFailed, what));
        if (!ok && op.Shift is { } s && await db.Shifts.SingleOrDefaultAsync(x => x.Id == s.Id && x.ClosedAtUtc == null) is { } shift)
            shift.RecordFailedPin();
        await db.SaveChangesAsync();
        return ok;
    }

#if DEBUG
    // DEV ONLY (Debug build): owner PIN 123456 when no PIN is set yet. Real setup = Alur 11.
    public static void AddDevPin(IDbContextFactory<WarnetDbContext> factory)
    {
        using var db = factory.CreateDbContext();
        if (db.Settings.Any(s => s.Key == Setting.OwnerPinHash)) return;
        db.Settings.Add(new Setting(Setting.OwnerPinHash, Hasher.HashPassword(null!, "123456")));
        db.SaveChanges();
    }
#endif
}

// Owner pages (Laporan, Data Awal, Pengaturan, "Hari ini" tab, member switch): after the PIN, ONE page is open
// until another menu, Kunci layar, shift close, the "Kunci" chip, or 5 minutes.
public sealed class OwnerGate(TimeProvider time)
{
    public static readonly TimeSpan OpenFor = TimeSpan.FromMinutes(5);

    private string? _area;
    private DateTimeOffset _until;

    public event Action? Changed;

    public bool IsOpen(string area) => _area == area && time.GetUtcNow() < _until;

    // Area that is open now, or null.
    public string? OpenArea => _area is not null && time.GetUtcNow() < _until ? _area : null;

    public TimeSpan Remaining => OpenArea is null ? TimeSpan.Zero : _until - time.GetUtcNow();

    public void Open(string area)
    {
        _area = area;
        _until = time.GetUtcNow() + OpenFor;
        Changed?.Invoke();
    }

    public void Lock()
    {
        if (_area is null) return;
        _area = null;
        Changed?.Invoke();
    }
}
