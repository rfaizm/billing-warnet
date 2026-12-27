using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Everything typed in the 6 steps of the first-setup wizard (nothing is saved before the last step).
public sealed record SetupData(
    string? Name, string? Username, string? Password, string? PasswordRepeat,
    string? Pin, string? PinRepeat, DateOnly GoLive, string? MidtransKey, bool MidtransProduction, string? BackupFolder);

// Alur 11 first setup (empty database): first operator, owner PIN, go-live date, prices (read only), Midtrans key
// (may be skipped), backup folder. All saved in ONE transaction at the end.
public sealed class SetupService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, MidtransClient midtrans, QrisKeyService qris)
{
    public async Task<bool> IsNeededAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return !await db.Operators.AnyAsync();
    }

    public DateOnly Today => DateOnly.FromDateTime(Fmt.ToJakarta(time.GetUtcNow().UtcDateTime));

    // Step 1..6 check (the wizard shows the message and stays on the step).
    public string? StepError(int step, SetupData d) => step switch
    {
        1 => SetupRules.NameError(d.Name) ?? SetupRules.UsernameError(d.Username) ?? SetupRules.PasswordError(d.Password, d.PasswordRepeat),
        2 => SetupRules.PinError(d.Pin, d.PinRepeat),
        3 => SetupRules.GoLiveError(d.GoLive, Today),
        5 => string.IsNullOrWhiteSpace(d.MidtransKey) || d.MidtransKey.Trim().Length >= 10 ? null : "Kunci terlalu pendek. Cek lagi, atau kosongkan untuk melewati.",
        6 => FolderError(d.BackupFolder),
        _ => null
    };

    private static string? FolderError(string? folder)
    {
        try { BackupService.CheckFolder(folder); return null; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    public async Task CompleteAsync(SetupData d)
    {
        for (var step = 1; step <= 6; step++)
            if (StepError(step, d) is { } error) throw new InvalidOperationException(error);
        var key = d.MidtransKey?.Trim();
        if (!string.IsNullOrEmpty(key) && await midtrans.TestKeyAsync(key, d.MidtransProduction) is { } keyError)
            throw new InvalidOperationException(keyError + " Atau kosongkan untuk melewati (bisa diisi nanti di Pengaturan → QRIS).");

        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.Operators.AnyAsync()) throw new InvalidOperationException("Setup sudah pernah selesai.");
        var now = time.GetUtcNow().UtcDateTime;
        var op = new Operator(SetupRules.NormalizeUsername(d.Username), d.Name!.Trim(), OperatorService.HashPassword(d.Password!));
        db.Operators.Add(op);
        await SettingsService.SetAsync(db, Setting.OwnerPinHash, OwnerPinService.HashPin(d.Pin!));
        await SettingsService.SetAsync(db, Setting.GoLiveDate, d.GoLive.ToString("yyyy-MM-dd"));
        await SettingsService.SetAsync(db, Setting.BackupFolder, d.BackupFolder!.Trim());
        await SettingsService.SetAsync(db, Setting.SetupDone, now.ToString("O"));
        if (!string.IsNullOrEmpty(key))
        {
            await SettingsService.SetAsync(db, Setting.MidtransKey, Warnet.Contracts.Dpapi.Protect(key, machine: false));
            await SettingsService.SetAsync(db, Setting.MidtransMode, d.MidtransProduction ? QrisKeyService.Production : QrisKeyService.Sandbox);
        }
        // A new installation has no paired PC yet: the default numbers are free until a PC is registered.
        foreach (var pc in await db.Pcs.Where(p => p.TokenHash == null).ToListAsync()) pc.Release();
        await db.SaveChangesAsync();
        db.AuditLogs.Add(new AuditLog(now, op.Id, AuditActions.SetupDone,
            $"setup selesai: operator {op.Username}, mulai pakai {d.GoLive:yyyy-MM-dd}, QRIS {(string.IsNullOrEmpty(key) ? "nanti" : "diisi")}"));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await qris.LoadAsync();
    }
}
