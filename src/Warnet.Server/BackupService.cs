using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record BackupFile(string Path, DateTime? DateLocal, int Pcs, int Members, string? Error);
public sealed record BackupState(string? Folder, DateTime? LastUtc, string? LastError, bool SameDriveAsDatabase, bool TooOld);

// Alur 11 (TRD 10.1): a copy of the database in the chosen folder, "Backup sekarang", automatically at shift close and
// at 04:00, kept 30 days (only files named "warnet-backup-*.db" and their ".media" picture folders are ever deleted,
// nothing else in that folder). The pictures (banner, product photos) are copied into "<backup name>.media" beside the file.
// A failed backup never blocks closing a shift, but it is shown (dashboard + Pengaturan).
// Restore ("Pulihkan dari backup", first screen only): checks the file, the schema version and the owner PIN stored in it,
// then COPIES it into place (the backup file itself is never moved or changed).
public sealed class BackupService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, string dbPath) : BackgroundService
{
    private static readonly PasswordHasher<object> PinHasher = new();
    private DateOnly? _lastNightly;
    private readonly SemaphoreSlim _one = new(1, 1);

    public BackupState State { get; private set; } = new(null, null, null, false, false);
    public string DatabasePath => dbPath;
    private string DataFolder => Path.GetDirectoryName(Path.GetFullPath(dbPath))!;

    // Picture folders beside the database (SettingsService.BannerFolder, PhotoStore "product-photos").
    public static readonly string[] MediaFolders = ["banner", "product-photos"];

    // Copies the picture folders from one place to another, file by file. A picture that cannot be read or written is
    // skipped (the screens show the normal icon instead): pictures never make a backup or restore fail.
    // Existing files are never overwritten. Returns how many files were skipped.
    public static int CopyMedia(string fromRoot, string toRoot)
    {
        var skipped = 0;
        foreach (var sub in MediaFolders)
        {
            var src = Path.Combine(fromRoot, sub);
            IEnumerable<string> files;
            try { files = Directory.Exists(src) ? Directory.GetFiles(src, "*", SearchOption.AllDirectories) : []; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; continue; }
            foreach (var file in files)
            {
                try
                {
                    var dest = Path.Combine(toRoot, sub, Path.GetRelativePath(src, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (!File.Exists(dest)) File.Copy(file, dest);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
            }
        }
        return skipped;
    }

    public async Task<BackupState> RefreshStateAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var folder = await SettingsService.GetAsync(db, Setting.BackupFolder);
        var last = DateTime.TryParse(await SettingsService.GetAsync(db, Setting.LastBackupUtc), null, System.Globalization.DateTimeStyles.RoundtripKind, out var l)
            ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : (DateTime?)null;
        var error = await SettingsService.GetAsync(db, Setting.LastBackupError);
        var now = time.GetUtcNow().UtcDateTime;
        return State = new BackupState(folder, last, string.IsNullOrEmpty(error) ? null : error,
            folder is not null && BackupRules.SameDrive(folder, dbPath),
            folder is not null && (last is null || now - last > BackupRules.TooOld));
    }

    public async Task SetFolderAsync(OperatorSession op, string? folder)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        var f = CheckFolder(folder);
        await using var db = await dbFactory.CreateDbContextAsync();
        await SettingsService.SetAsync(db, Setting.BackupFolder, f);
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, who.Id, AuditActions.SettingChanged, $"Folder backup: {f}"));
        await db.SaveChangesAsync();
        await RefreshStateAsync();
    }

    public static string CheckFolder(string? folder)
    {
        var f = (folder ?? "").Trim();
        if (f.Length < 3 || !Path.IsPathFullyQualified(f)) throw new InvalidOperationException("Pilih folder lengkap, contoh: D:\\WarnetBackup");
        try { Directory.CreateDirectory(f); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        { throw new InvalidOperationException("Folder tidak bisa dipakai (drive tidak ada / tidak boleh ditulis)."); }
        return f;
    }

    // null = done. Never throws: the reason is saved and shown.
    public async Task<string?> BackupNowAsync(string why)
    {
        await _one.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var folder = await SettingsService.GetAsync(db, Setting.BackupFolder);
            var now = time.GetUtcNow().UtcDateTime;
            string? error = null;
            if (folder is null) error = "Folder backup belum diatur.";
            else
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var local = Fmt.ToJakarta(now);
                    var n = 0;
                    string dest;
                    while (File.Exists(dest = Path.Combine(folder, BackupRules.FileName(local, n)))
                        || Directory.Exists(Path.Combine(folder, BackupRules.MediaFolderName(BackupRules.FileName(local, n))))) n++;
                    await using (var source = new SqliteConnection($"Data Source={dbPath}"))
                    await using (var target = new SqliteConnection($"Data Source={dest};Pooling=False"))
                    {
                        await source.OpenAsync();
                        await target.OpenAsync();
                        source.BackupDatabase(target);
                        // One plain file (no -wal / -shm beside it), so reading the backup later never adds files.
                        await using var plain = target.CreateCommand();
                        plain.CommandText = "PRAGMA journal_mode=DELETE";
                        await plain.ExecuteNonQueryAsync();
                    }
                    CopyMedia(DataFolder, Path.Combine(folder, BackupRules.MediaFolderName(Path.GetFileName(dest))));
                    Prune(folder, local);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
                {
                    error = $"Backup gagal: {ex.Message}";
                }
            }
            if (error is null) await SettingsService.SetAsync(db, Setting.LastBackupUtc, now.ToString("O"));
            await SettingsService.SetAsync(db, Setting.LastBackupError, error ?? "");
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.Backup, error is null ? $"backup selesai ({why})" : $"{error} ({why})"));
            await db.SaveChangesAsync();
            await RefreshStateAsync();
            return error;
        }
        finally { _one.Release(); }
    }

    // Keep 30 days. Only our own file names; every other file in that folder is left alone.
    public static int Prune(string folder, DateTime nowLocal)
    {
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(file);
            if (!BackupRules.IsOurs(name) || BackupRules.DateOf(name) is not { } date || nowLocal - date <= BackupRules.Keep) continue;
            File.Delete(file);
            removed++;
        }
        foreach (var dir in Directory.EnumerateDirectories(folder))   // our picture folders, same age rule
        {
            var name = Path.GetFileName(dir);
            if (!BackupRules.IsOurMedia(name) || BackupRules.DateOf(Path.ChangeExtension(name, ".db")) is not { } date || nowLocal - date <= BackupRules.Keep) continue;
            try { Directory.Delete(dir, recursive: true); removed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }

    // Every minute: the 04:00 backup (once a day).
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await RefreshStateAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var local = Fmt.ToJakarta(time.GetUtcNow().UtcDateTime);
                var today = DateOnly.FromDateTime(local);
                if (local.Hour == 4 && _lastNightly != today && State.Folder is not null)
                {
                    _lastNightly = today;
                    await BackupNowAsync("otomatis 04:00");
                }
                else await RefreshStateAsync();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Backup: {ex.Message}"); }
        }
    }

    // ================= before an upgrade (Alur 11 part 2) =================

    // A newer app version found database changes to apply (and the database is not new): copy it first.
    public static bool NeedsUpgradeCopy(int pendingMigrations, bool anyApplied) => pendingMigrations > 0 && anyApplied;

    // "<data folder>\sebelum-upgrade\warnet-sebelum-upgrade-yyyyMMdd-HHmm.db" (SQLite backup API, one plain file).
    // Never throws: the upgrade goes on, the reason is written to the log folder.
    public static string? CopyBeforeUpgrade(string dbPath, DateTime nowLocal)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "sebelum-upgrade");
            Directory.CreateDirectory(folder);
            var dest = Path.Combine(folder, $"warnet-sebelum-upgrade-{nowLocal:yyyyMMdd-HHmm}.db");
            for (var n = 1; File.Exists(dest); n++) dest = Path.Combine(folder, $"warnet-sebelum-upgrade-{nowLocal:yyyyMMdd-HHmm}-{n}.db");
            using (var source = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            using (var target = new SqliteConnection($"Data Source={dest};Pooling=False"))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
                using var plain = target.CreateCommand();
                plain.CommandText = "PRAGMA journal_mode=DELETE";
                plain.ExecuteNonQuery();
            }
            return dest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "logs", "upgrade.log"), $"{nowLocal:O} backup sebelum upgrade gagal: {ex.Message}\n"); } catch { }
            return null;
        }
    }

    // ================= restore (first screen, empty database only) =================

    public async Task<bool> DatabaseHasDataAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Operators.AnyAsync();
    }

    public static IReadOnlyList<BackupFile> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder).Where(f => BackupRules.IsOurs(Path.GetFileName(f)))
            .Select(Describe).OrderByDescending(b => b.DateLocal).ToList();
    }

    // Date + number of PCs and members, read without changing the file.
    public static BackupFile Describe(string path)
    {
        try
        {
            // immutable: read only, and SQLite never writes anything beside the file (also older backups in WAL mode).
            using var c = new SqliteConnection($"Data Source={new Uri(Path.GetFullPath(path)).AbsoluteUri}?immutable=1;Mode=ReadOnly;Pooling=False");
            c.Open();
            int Count(string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt32(cmd.ExecuteScalar()); }
            return new BackupFile(path, BackupRules.DateOf(Path.GetFileName(path)),
                Count("SELECT COUNT(*) FROM Pcs WHERE Registered = 1"), Count("SELECT COUNT(*) FROM Members"), null);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or FormatException)
        {
            return new BackupFile(path, BackupRules.DateOf(Path.GetFileName(path)), 0, 0, "File ini tidak bisa dibaca.");
        }
    }

    // Copies the backup into place. Refused when the database already has data. The app restarts afterwards.
    public async Task RestoreAsync(string backupPath, string? pin)
    {
        if (await DatabaseHasDataAsync()) throw new InvalidOperationException("Database sudah berisi data. Pulihkan hanya bisa di aplikasi yang baru dipasang.");
        if (!File.Exists(backupPath)) throw new InvalidOperationException("File backup tidak ditemukan.");
        var temp = Path.Combine(Path.GetTempPath(), $"warnet-restore-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(backupPath, temp);   // all checks on a copy: the backup file is never opened for writing
            await using (var c = new SqliteConnection($"Data Source={temp};Pooling=False"))
            {
                await c.OpenAsync();
                if (await ScalarAsync(c, "PRAGMA integrity_check") is not "ok") throw new InvalidOperationException("File backup rusak. Pilih backup lain.");
                await using var probe = await dbFactory.CreateDbContextAsync();
                var known = probe.Database.GetMigrations().ToHashSet();
                List<string> applied = [];
                try
                {
                    await using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory";
                    await using var r = await cmd.ExecuteReaderAsync();
                    while (await r.ReadAsync()) applied.Add(r.GetString(0));
                }
                catch (SqliteException) { throw new InvalidOperationException("Ini bukan file backup C3NeT."); }
                if (applied.Any(m => !known.Contains(m))) throw new InvalidOperationException("Backup ini dari versi aplikasi yang lebih baru. Perbarui aplikasi dulu.");
                var hash = await ScalarAsync(c, $"SELECT Value FROM Settings WHERE Key = '{Setting.OwnerPinHash}'");
                if (hash is null || pin is not { Length: 6 } || PinHasher.VerifyHashedPassword(null!, hash, pin) == PasswordVerificationResult.Failed)
                    throw new InvalidOperationException("PIN owner salah (PIN yang dipakai di data backup itu).");
            }
            SqliteConnection.ClearAllPools();
            foreach (var extra in new[] { dbPath + "-wal", dbPath + "-shm" }) if (File.Exists(extra)) File.Delete(extra);
            File.Copy(temp, dbPath, overwrite: true);
            await using var db = await dbFactory.CreateDbContextAsync();
            await db.Database.MigrateAsync();
            // The pictures, when the backup has them (older backups have no ".media" folder: the screens show icons).
            var media = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(backupPath))!, BackupRules.MediaFolderName(Path.GetFileName(backupPath)));
            if (Directory.Exists(media)) CopyMedia(media, DataFolder);
            db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, null, AuditActions.Backup, $"dipulihkan dari {Path.GetFileName(backupPath)}"));
            await db.SaveChangesAsync();
        }
        catch (SqliteException) { throw new InvalidOperationException("File backup rusak. Pilih backup lain."); }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    private static async Task<string?> ScalarAsync(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }
}
