using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public sealed record PriceRow(int PackageId, int ClassId, string ClassName, int Hours, long Price, bool Sold, bool MemberOnly);
public sealed record OperatorRow(int Id, string Name, string Username, bool Active, bool OnShift);
public sealed record BannerSettings(string Text, bool On, string? ImageFile);

// Alur 11 Pengaturan (owner PIN): Harga, Aturan, Operator, Banner. Every change is written to the audit log
// (never a password, PIN or key). The values the clock needs every second are cached here.
public sealed class SettingsService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, string dataFolder)
{
    private int[]? _warnings;
    private int? _grace;
    private Dictionary<int, int>? _validity;
    private BannerSettings? _banner;

    public string BannerFolder => Path.Combine(dataFolder, "banner");

    // ================= Harga =================

    public async Task<IReadOnlyList<PriceRow>> PricesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        return (await db.Packages.OrderBy(p => p.PcClassId).ThenBy(p => p.Hours).ToListAsync())
            .Select(p => new PriceRow(p.Id, p.PcClassId, classes[p.PcClassId], p.Hours, p.Price, p.Active, p.MemberOnly)).ToList();
    }

    public async Task<IReadOnlyDictionary<int, int>> ValidityAsync()
    {
        if (_validity is { } v) return v;
        await using var db = await dbFactory.CreateDbContextAsync();
        return await ValidityAsync(db);
    }

    public async Task<IReadOnlyDictionary<int, int>> ValidityAsync(WarnetDbContext db) =>
        _validity ??= PriceRules.ParseValidity(await GetAsync(db, Setting.PackageValidity));

    // One package of one class. Validity (5 / 10 / 100 Jam) is shared by all classes. New purchases only:
    // a cash order that is already open keeps its price (it was saved with it).
    public async Task<string> SetPackageAsync(OperatorSession op, int packageId, long price, bool sold, int? validityHours)
    {
        var who = Who(op);
        if (PriceRules.PriceError(price) is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Packages.SingleAsync(x => x.Id == packageId);
        var cls = await db.PcClasses.SingleAsync(c => c.Id == p.PcClassId);
        if (p.Hours == 1 && !sold) throw new InvalidOperationException("Paket 1 Jam selalu dijual (ini tarif per jam).");
        if (!sold && p.Hours is 10 or PackagePricing.MemberOnlyHours && await MemberService.FeatureOnAsync(db))
        {
            var other = p.Hours == 10 ? PackagePricing.MemberOnlyHours : 10;
            if (!await db.Packages.AnyAsync(x => x.PcClassId == p.PcClassId && x.Hours == other && x.Active))
                throw new InvalidOperationException("Daftar member butuh paket 10 atau 100 Jam. Salah satu harus tetap dijual.");
        }
        var old = p.Price;
        p.SetPrice(price);
        p.SetSold(sold);
        var text = $"Harga {cls.Name} {p.Hours} Jam: {Fmt.Rp(old)} -> {Fmt.Rp(price)}, dijual {(sold ? "ya" : "tidak")}";
        if (validityHours is { } vh && p.Hours > 1)
        {
            if (!PriceRules.ValidityOptions.TryGetValue(p.Hours, out var allowed) || !allowed.Contains(vh))
                throw new InvalidOperationException("Pilih masa berlaku dari daftar.");
            var validity = new Dictionary<int, int>(await ValidityAsync(db)) { [p.Hours] = vh };
            await SetAsync(db, Setting.PackageValidity, PriceRules.FormatValidity(validity));
            text += $", masa berlaku {p.Hours} Jam = {PriceRules.ValidityText(p.Hours, vh)} (semua kelas)";
            _validity = validity;
        }
        Audit(db, who.Id, AuditActions.SettingChanged, text);
        await db.SaveChangesAsync();
        return $"{cls.Name} {p.Hours} Jam: {(old == price ? Fmt.Rp(price) : $"{Fmt.Rp(old)} → {Fmt.Rp(price)}")}{(sold ? "" : " · tidak dijual")}. Berlaku untuk pembelian baru.";
    }

    // ================= Aturan =================

    public int[] Warnings => _warnings ?? RuleOptions.DefaultWarnings;
    public int GraceSeconds => _grace ?? PcSession.GraceSeconds;

    // Read once (the clock asks every second; the cache is filled at start and on every change).
    public async Task LoadRulesAsync(WarnetDbContext db)
    {
        if (_warnings is not null) return;
        _warnings = RuleOptions.ParseWarnings(await GetAsync(db, Setting.WarningMinutes));
        _grace = int.TryParse(await GetAsync(db, Setting.GraceSeconds), out var g) && RuleOptions.GraceChoices.Contains(g) ? g : PcSession.GraceSeconds;
    }

    public async Task SetWarningsAsync(OperatorSession op, int[] minutes)
    {
        var who = Who(op);
        var list = minutes.Where(RuleOptions.WarningChoices.Contains).Distinct().OrderDescending().ToArray();
        if (list.Length == 0) throw new InvalidOperationException("Minimal satu peringatan.");
        await using var db = await dbFactory.CreateDbContextAsync();
        await SetAsync(db, Setting.WarningMinutes, string.Join(",", list));
        Audit(db, who.Id, AuditActions.SettingChanged, $"Peringatan sebelum habis: {string.Join(", ", list)} menit");
        await db.SaveChangesAsync();
        _warnings = list;
    }

    public async Task SetGraceAsync(OperatorSession op, int seconds)
    {
        var who = Who(op);
        if (!RuleOptions.GraceChoices.Contains(seconds)) throw new InvalidOperationException("Pilih 30 detik, 1 menit, atau 2 menit.");
        await using var db = await dbFactory.CreateDbContextAsync();
        await SetAsync(db, Setting.GraceSeconds, seconds.ToString());
        Audit(db, who.Id, AuditActions.SettingChanged, $"Masa tenggang: {seconds} detik");
        await db.SaveChangesAsync();
        _grace = seconds;
    }

    // ================= Operator =================

    public async Task<IReadOnlyList<OperatorRow>> OperatorsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var open = await db.Shifts.Where(s => s.ClosedAtUtc == null).Select(s => (int?)s.OperatorId).FirstOrDefaultAsync();
        return (await db.Operators.OrderBy(o => o.DisplayName).ToListAsync())
            .Select(o => new OperatorRow(o.Id, o.DisplayName, o.Username, o.IsActive, o.Id == open)).ToList();
    }

    public async Task<string> AddOperatorAsync(OperatorSession op, string? name, string? username, string? password)
    {
        var who = Who(op);
        if (SetupRules.NameError(name) is { } e1) throw new InvalidOperationException(e1);
        if (SetupRules.UsernameError(username) is { } e2) throw new InvalidOperationException(e2);
        if (SetupRules.PasswordError(password, password) is { } e3) throw new InvalidOperationException(e3);
        await using var db = await dbFactory.CreateDbContextAsync();
        var user = SetupRules.NormalizeUsername(username);
        var display = name!.Trim();
        if (await db.Operators.AnyAsync(o => o.Username == user)) throw new InvalidOperationException("Username sudah dipakai.");
        if ((await db.Operators.Select(o => o.DisplayName).ToListAsync()).Any(n => string.Equals(n, display, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Nama ini sudah ada. Pakai nama lain supaya laporan tidak tertukar.");
        db.Operators.Add(new Operator(user, display, OperatorService.HashPassword(password!)));
        Audit(db, who.Id, AuditActions.OperatorChanged, $"operator baru: {display} ({user})");
        await db.SaveChangesAsync();
        return $"Operator {display} ditambahkan. Bisa login sekarang.";
    }

    public async Task<string> SetOperatorPasswordAsync(OperatorSession op, int operatorId, string? password)
    {
        var who = Who(op);
        if (SetupRules.PasswordError(password, password) is { } e) throw new InvalidOperationException(e);
        await using var db = await dbFactory.CreateDbContextAsync();
        var o = await db.Operators.SingleAsync(x => x.Id == operatorId);
        o.SetPassword(OperatorService.HashPassword(password!));
        Audit(db, who.Id, AuditActions.OperatorChanged, $"password {o.DisplayName} diganti");
        await db.SaveChangesAsync();
        return $"Password {o.DisplayName} sudah diganti.";
    }

    // Never deleted. Not the operator of the open shift, never the last active one.
    public async Task<string> SetOperatorActiveAsync(OperatorSession op, int operatorId, bool active)
    {
        var who = Who(op);
        await using var db = await dbFactory.CreateDbContextAsync();
        var o = await db.Operators.SingleAsync(x => x.Id == operatorId);
        if (!active)
        {
            if (await db.Shifts.AnyAsync(s => s.ClosedAtUtc == null && s.OperatorId == operatorId))
                throw new InvalidOperationException($"{o.DisplayName} sedang shift. Tutup shift dulu.");
            if (await db.Operators.CountAsync(x => x.IsActive && x.Id != operatorId) == 0)
                throw new InvalidOperationException("Harus ada minimal satu operator aktif.");
        }
        o.SetActive(active);
        Audit(db, who.Id, AuditActions.OperatorChanged, $"{o.DisplayName} {(active ? "diaktifkan" : "dinonaktifkan")}");
        await db.SaveChangesAsync();
        return active ? $"{o.DisplayName} aktif lagi." : $"{o.DisplayName} dinonaktifkan.";
    }

    // ================= Banner =================

    public async Task<BannerSettings> BannerAsync()
    {
        if (_banner is { } b) return Checked(b);
        await using var db = await dbFactory.CreateDbContextAsync();
        return await BannerAsync(db);
    }

    public async Task<BannerSettings> BannerAsync(WarnetDbContext db)
    {
        if (_banner is { } b) return Checked(b);
        var raw = await GetAsync(db, Setting.Banner);
        try { _banner = raw is null ? null : JsonSerializer.Deserialize<BannerSettings>(raw); } catch (JsonException) { _banner = null; }
        return Checked(_banner ??= new BannerSettings("", true, null));
    }

    // The picture file is gone (e.g. restored from a backup without pictures): text only, no broken picture.
    private BannerSettings Checked(BannerSettings b) => b.ImageFile is { } f && BannerPath(f) is null ? b with { ImageFile = null } : b;

    // image: new picture (checked by its content: PNG or JPG, max 2 MB); removeImage: back to text only.
    public async Task<string> SetBannerAsync(OperatorSession op, string? text, bool on, byte[]? image, bool removeImage)
    {
        var who = Who(op);
        var t = (text ?? "").Trim();
        if (t.Length > BannerRules.MaxText) throw new InvalidOperationException("Teks banner maksimal 90 huruf.");
        if (image is not null && BannerRules.ImageError(image) is { } e) throw new InvalidOperationException(e);
        var current = await BannerAsync();
        var file = removeImage ? null : current.ImageFile;
        if (image is not null)
        {
            Directory.CreateDirectory(BannerFolder);
            file = $"banner-{Guid.NewGuid():N}.{BannerRules.ImageKind(image)}";
            await File.WriteAllBytesAsync(Path.Combine(BannerFolder, file), image);
        }
        var banner = new BannerSettings(t, on, file);
        await using var db = await dbFactory.CreateDbContextAsync();
        await SetAsync(db, Setting.Banner, JsonSerializer.Serialize(banner));
        Audit(db, who.Id, AuditActions.SettingChanged, $"Banner: {(on ? "tampil" : "mati")}, teks \"{t}\"{(file is null ? "" : ", dengan gambar")}");
        await db.SaveChangesAsync();
        _banner = banner;
        return on ? "Banner disimpan. Tampil di semua PC." : "Banner disimpan (tidak tampil).";
    }

    // Only our own file names (served at /banner/{name}).
    public string? BannerPath(string name) =>
        name.StartsWith("banner-") && !name.Contains('/') && !name.Contains('\\') && !name.Contains("..")
        && File.Exists(Path.Combine(BannerFolder, name)) ? Path.Combine(BannerFolder, name) : null;

    // ================= inside =================

    internal static async Task<string?> GetAsync(WarnetDbContext db, string key) =>
        await db.Settings.Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync();

    internal static async Task SetAsync(WarnetDbContext db, string key, string value)
    {
        var row = db.Settings.Local.FirstOrDefault(s => s.Key == key) ?? await db.Settings.SingleOrDefaultAsync(s => s.Key == key);
        if (row is null) db.Settings.Add(new Setting(key, value));
        else row.Set(value);
    }

    private void Audit(WarnetDbContext db, int operatorId, string action, string detail) =>
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, operatorId, action, detail));

    private static Operator Who(OperatorSession op) =>
        op.Operator ?? throw new InvalidOperationException("Login dulu.");
}
