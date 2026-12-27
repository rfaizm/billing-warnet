using System.Text.RegularExpressions;

namespace Warnet.Core;

// Alur 11: first setup, Pengaturan, pairing, backup. Pure rules, no database.
public static partial class SetupRules
{
    public const int NameMin = 2, NameMax = 20, PasswordMin = 4, GoLiveMaxDays = 31;

    [GeneratedRegex("^[a-z0-9_.]{3,20}$")]
    private static partial Regex UsernamePattern();

    public static string NormalizeUsername(string? u) => (u ?? "").Trim().ToLowerInvariant();

    public static string? NameError(string? name)
    {
        var n = (name ?? "").Trim();
        return n.Length < NameMin ? "Isi nama (min. 2 huruf)." : n.Length > NameMax ? "Nama maksimal 20 huruf." : null;
    }

    public static string? UsernameError(string? username) =>
        UsernamePattern().IsMatch(NormalizeUsername(username)) ? null : "Username 3–20 huruf kecil atau angka, tanpa spasi.";

    public static string? PasswordError(string? password, string? repeat)
    {
        if ((password ?? "").Length < PasswordMin) return "Password minimal 4 huruf/angka.";
        return password != repeat ? "Password dan ulangannya tidak sama." : null;
    }

    public static bool WeakPin(string pin) => pin.Distinct().Count() == 1 || pin is "123456" or "654321";

    public static string? PinError(string? pin, string? repeat)
    {
        if (pin is not { Length: 6 } || !pin.All(char.IsAsciiDigit)) return "PIN harus 6 angka.";
        if (WeakPin(pin)) return "PIN terlalu mudah ditebak. Pilih angka lain.";
        return pin != repeat ? "PIN dan ulangannya tidak sama." : null;
    }

    public static string? GoLiveError(DateOnly date, DateOnly today) =>
        Math.Abs(date.DayNumber - today.DayNumber) > GoLiveMaxDays ? "Tanggal terlalu jauh. Paling jauh 31 hari dari hari ini." : null;
}

// Pengaturan → Harga. Prices change for NEW purchases only (open orders keep their price).
public static class PriceRules
{
    public const long Min = 500, Step = 500;

    // Validity choices per package size (shared by all classes). 1 Jam is always "s/d 23:59 hari itu".
    public static readonly IReadOnlyDictionary<int, int[]> ValidityOptions = new Dictionary<int, int[]>
    {
        [5] = [12, 24, 48], [10] = [24, 48, 72], [PackagePricing.MemberOnlyHours] = [720, 1440, 2160]
    };
    public static readonly IReadOnlyDictionary<int, int> DefaultValidity = new Dictionary<int, int>
    {
        [5] = 24, [10] = 48, [PackagePricing.MemberOnlyHours] = 720
    };

    public static string? PriceError(long price) =>
        price < Min ? "Isi harga (minimal Rp500)." : price % Step != 0 ? "Harga harus kelipatan Rp500." : null;

    // Warnings only (the owner may still save).
    public static string? Warning(int hours, long newPrice, long oldPrice, long hourlyRate)
    {
        if (hours > 1 && newPrice >= hourlyRate * hours)
            return $"Lebih mahal atau sama dengan beli {hours} × 1 jam ({Fmt.Rp(hourlyRate * hours)}). Yakin?";
        return newPrice != oldPrice && Math.Abs(newPrice - oldPrice) > oldPrice / 2
            ? $"Beda jauh dari harga lama ({Fmt.Rp(oldPrice)}). Cek jumlah nolnya." : null;
    }

    public static string ValidityText(int hours, int validityHours) =>
        hours == 1 ? "s/d 23:59" : validityHours > 72 ? $"{validityHours / 24} hari" : $"{validityHours} jam";

    // "5=24;10=48;100=720"
    public static string FormatValidity(IReadOnlyDictionary<int, int> v) => string.Join(";", v.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));

    public static Dictionary<int, int> ParseValidity(string? raw)
    {
        var result = new Dictionary<int, int>(DefaultValidity);
        foreach (var part in (raw ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (part.Split('=') is [var k, var val] && int.TryParse(k, out var hours) && int.TryParse(val, out var vh)
                && ValidityOptions.TryGetValue(hours, out var allowed) && allowed.Contains(vh))
                result[hours] = vh;
        return result;
    }
}

// Pengaturan → Aturan.
public static class RuleOptions
{
    public static readonly int[] WarningChoices = [15, 10, 5, 3, 1];
    public static readonly int[] DefaultWarnings = [10, 5, 1];
    public static readonly int[] GraceChoices = [30, 60, 120];

    public static int[] ParseWarnings(string? raw)
    {
        var list = (raw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var m) ? m : 0).Where(WarningChoices.Contains).Distinct().OrderDescending().ToArray();
        return list.Length == 0 ? DefaultWarnings : list;
    }
}

// Alur 11 pairing (TRD 7.1): a new PC shows a 6-digit code; the operator types it in Pengaturan → PC.
public static class PairingRules
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public const int MinNumber = 1, MaxNumber = 99;
    public const string WrongCode = "Kode tidak cocok. Cek lagi di layar PC.";
    public const string ExpiredCode = "Kode ini sudah lewat 10 menit. Lihat kode baru di layar PC.";

    public static bool IsCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    public static string? NumberError(int number) =>
        number is < MinNumber or > MaxNumber ? "Nomor PC harus 1 sampai 99." : null;

    public static string NewCode() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();

    // 32 random bytes, sent once to the PC. The server keeps only the SHA-256 hash.
    public static string NewToken() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}

// Backups: "warnet-backup-20261227-0400.db" in the chosen folder. Only files with exactly this pattern are ever deleted.
public static partial class BackupRules
{
    public const string Prefix = "warnet-backup-";
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);
    public static readonly TimeSpan TooOld = TimeSpan.FromHours(26);

    [GeneratedRegex(@"^warnet-backup-(\d{8})-(\d{4})(-\d+)?\.db$")]
    private static partial Regex NamePattern();

    public static string FileName(DateTime localTime, int n = 0) =>
        $"{Prefix}{localTime:yyyyMMdd-HHmm}{(n > 0 ? "-" + n : "")}.db";

    public static bool IsOurs(string fileName) => NamePattern().IsMatch(fileName);

    // The pictures (banner + product photos) of a backup: a folder beside it, "warnet-backup-20261227-0400.media".
    public static string MediaFolderName(string backupFileName) => Path.ChangeExtension(backupFileName, ".media");
    public static bool IsOurMedia(string folderName) =>
        folderName.EndsWith(".media", StringComparison.Ordinal) && IsOurs(Path.ChangeExtension(folderName, ".db"));

    // Date in the name (local time), or null.
    public static DateTime? DateOf(string fileName)
    {
        var m = NamePattern().Match(fileName);
        return m.Success && DateTime.TryParseExact(m.Groups[1].Value + m.Groups[2].Value, "yyyyMMddHHmm", null,
            System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    }

    public static bool SameDrive(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}

// Banner on the PC lock screens: PNG or JPG up to 2 MB, checked by the file content (not the extension).
public static class BannerRules
{
    public const int MaxBytes = 2 * 1024 * 1024, MaxText = 90;

    public static string? ImageKind(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? "png"
        : b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "jpg" : null;

    public static string? ImageError(byte[] bytes) =>
        bytes.Length > MaxBytes || ImageKind(bytes) is null ? "Gambar harus PNG atau JPG, paling besar 2 MB." : null;
}
