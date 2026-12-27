using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Unreadable = a key is stored but this computer cannot decrypt it (database restored on another computer).
public sealed record QrisStatus(bool Configured, bool Production, bool Unreadable);

// Alur 11 Pengaturan → QRIS: the Midtrans Server Key. Tested against Midtrans before saving (no payment is made),
// stored with Windows DPAPI (only this Windows user can decrypt it), never shown, logged or backed up in plain form.
// Debug build only: without a stored key, the key from "dotnet user-secrets" is used (developer).
public sealed class QrisKeyService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, MidtransClient midtrans, MidtransOptions devFallback)
{
    public const string Sandbox = "sandbox", Production = "production";

    public QrisStatus Status { get; private set; } = new(false, false, false);

    public async Task LoadAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var stored = await SettingsService.GetAsync(db, Setting.MidtransKey);
        var production = await SettingsService.GetAsync(db, Setting.MidtransMode) == Production;
        if (stored is not null)
        {
            var key = Dpapi.Unprotect(stored, machine: false);
            if (key is null)
            {
                midtrans.Use(new MidtransOptions(null));
                Status = new QrisStatus(false, production, Unreadable: true);
                return;
            }
            midtrans.Use(new MidtransOptions(key, production));
            Status = new QrisStatus(true, production, false);
            return;
        }
#if DEBUG
        midtrans.Use(devFallback);
        Status = new QrisStatus(devFallback.IsConfigured, devFallback.IsProduction, false);
#else
        _ = devFallback;   // Release: user-secrets are never used
        midtrans.Use(new MidtransOptions(null));
        Status = new QrisStatus(false, false, false);
#endif
    }

    // key empty = keep the stored key (only allowed when the mode does not change).
    // production needs confirmProduction (real money).
    public async Task<string> SaveAsync(OperatorSession? op, string? key, bool production, bool confirmProduction)
    {
        if (production && !confirmProduction) throw new InvalidOperationException("Mode Asli memakai uang sungguhan. Centang konfirmasi dulu.");
        key = key?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            if (!Status.Configured) throw new InvalidOperationException("Isi Server Key dulu.");
            if (Status.Production != production) throw new InvalidOperationException("Mode diganti. Isi Server Key untuk mode ini.");
            return "Tidak ada yang diubah.";
        }
        if (key.Length < 10) throw new InvalidOperationException("Kunci terlalu pendek. Cek lagi.");
        if (await midtrans.TestKeyAsync(key, production) is { } error) throw new InvalidOperationException(error);

        await using var db = await dbFactory.CreateDbContextAsync();
        await SettingsService.SetAsync(db, Setting.MidtransKey, Dpapi.Protect(key, machine: false));
        await SettingsService.SetAsync(db, Setting.MidtransMode, production ? Production : Sandbox);
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, op?.Operator?.Id, AuditActions.SettingChanged,
            $"QRIS: kunci baru disimpan, mode {(production ? "Asli" : "Uji coba")}"));   // never the key
        await db.SaveChangesAsync();
        midtrans.Use(new MidtransOptions(key, production));
        Status = new QrisStatus(true, production, false);
        return "Kunci benar. QRIS siap dipakai.";
    }

}
