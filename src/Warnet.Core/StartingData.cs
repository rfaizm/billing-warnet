using System.Globalization;
using System.Text.RegularExpressions;

namespace Warnet.Core;

// Alur 12 "Data Awal" (PRD 8.12): what the warnet had before this app.

public enum IncomeSource { Billing, Fnb, Other }

// Old income of one month and source, typed by the owner (FR-D9..D13). Never in the ledger.
public sealed class HistoricalIncome
{
    public int Id { get; private set; }
    public string Month { get; private set; } = "";   // "yyyy-MM"
    public IncomeSource Source { get; private set; }
    public long Amount { get; private set; }
    public string? Note { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    private HistoricalIncome() { }

    public HistoricalIncome(string month, IncomeSource source, long amount, string? note, DateTime nowUtc)
    {
        Month = month;
        Source = source;
        Set(amount, note, nowUtc);
    }

    public void Set(long amount, string? note, DateTime nowUtc)
    {
        Amount = amount;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        UpdatedAtUtc = nowUtc;
    }
}

// One Excel upload (FR-D6 / FR-D20).
public sealed class ImportBatch
{
    public int Id { get; private set; }
    public string FileName { get; private set; } = "";
    public DateTime AtUtc { get; private set; }
    public int OperatorId { get; private set; }
    public int Saved { get; private set; }
    public int NotSaved { get; private set; }

    private ImportBatch() { }

    public ImportBatch(string fileName, int operatorId, int saved, int notSaved, DateTime nowUtc)
    {
        FileName = fileName.Length > 120 ? fileName[..120] : fileName;
        OperatorId = operatorId;
        Saved = saved;
        NotSaved = notSaved;
        AtUtc = nowUtc;
    }
}

// One carried-over package (FR-D1..D8, D14..D22). Never edited; voided once (crossed out, stays visible).
public sealed class PindahanEntry
{
    public int Id { get; private set; }
    public int MemberId { get; private set; }
    public int HourBatchId { get; private set; }
    public string CustomerName { get; private set; } = "";
    public string Username { get; private set; } = "";     // as it was when entered (stays readable after a void)
    public string? Phone { get; private set; }
    public int PcClassId { get; private set; }
    public int PackageHours { get; private set; }
    public int MinutesRemaining { get; private set; }      // at the moment it was entered
    public DateOnly PurchaseDate { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public string? ExpiryProof { get; private set; }       // only when the expiry was typed (FR-D16)
    public bool NewAccount { get; private set; }
    public int? ImportBatchId { get; private set; }
    public int OperatorId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? VoidedAtUtc { get; private set; }
    public int? VoidedByOperatorId { get; private set; }
    public string? VoidReason { get; private set; }
    public int MinutesPlayedAtVoid { get; private set; }

    private PindahanEntry() { }

    public PindahanEntry(int memberId, int hourBatchId, string customerName, string username, string? phone, int pcClassId,
        int packageHours, int minutesRemaining, DateOnly purchaseDate, DateTime expiresAtUtc, string? expiryProof,
        bool newAccount, int? importBatchId, int operatorId, DateTime nowUtc)
    {
        MemberId = memberId;
        HourBatchId = hourBatchId;
        CustomerName = customerName;
        Username = username;
        Phone = phone;
        PcClassId = pcClassId;
        PackageHours = packageHours;
        MinutesRemaining = minutesRemaining;
        PurchaseDate = purchaseDate;
        ExpiresAtUtc = expiresAtUtc;
        ExpiryProof = expiryProof;
        NewAccount = newAccount;
        ImportBatchId = importBatchId;
        OperatorId = operatorId;
        CreatedAtUtc = nowUtc;
    }

    public bool IsVoided => VoidedAtUtc is not null;

    public void Void(string reason, int minutesPlayed, int operatorId, DateTime nowUtc)
    {
        if (IsVoided) throw new InvalidOperationException("Sudah dibatalkan.");
        VoidReason = reason;
        MinutesPlayedAtVoid = minutesPlayed;
        VoidedByOperatorId = operatorId;
        VoidedAtUtc = nowUtc;
    }
}

public static partial class StartingDataRules
{
    public static readonly int[] Packages = [5, 10, PackagePricing.MemberOnlyHours];
    public const int MaxRows = 1000;
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public static readonly string[] Columns = ["nama", "username", "no_hp", "kelas", "paket", "sisa_jam", "tanggal_beli"];
    public static readonly string[] VoidReasons = ["Salah jam", "Salah kelas", "Salah tanggal", "Dobel", "Lainnya"];

    public static string? NameError(string? name) =>
        (name ?? "").Trim().Length is < 2 or > 40 ? "Nama pelanggan 2–40 huruf." : null;

    // FR-D15: 5 / 10 / 100 h; remaining > 0 and not more than the package; minutes 0–59.
    public static string? PackageError(int hours) => Packages.Contains(hours) ? null : "Paket harus 5, 10, atau 100 Jam.";

    public static string? RemainingError(int packageHours, int hours, int minutes)
    {
        if (minutes is < 0 or > 59) return "Menit 0–59.";
        if (hours < 0) return "Sisa jam tidak boleh minus.";
        var total = hours * 60 + minutes;
        if (total <= 0) return "Sisa jam harus lebih dari 0.";
        if (total > packageHours * 60) return $"Sisa jam lebih dari paket ({packageHours} Jam).";
        return null;
    }

    // "63:30" -> 63 h 30 min, "63" -> 63 h. "63.30" (looks like hours with a dot) is refused: ambiguous.
    public static (int Hours, int Minutes)? ParseRemaining(string? text)
    {
        var t = (text ?? "").Trim();
        var m = RemainingPattern().Match(t);
        if (!m.Success) return null;
        var h = int.Parse(m.Groups[1].Value);
        var min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        return min > 59 ? null : (h, min);
    }

    // A real Excel time / duration cell: a number of days (63:30 = 2.6458 days).
    public static (int Hours, int Minutes) FromExcelDays(double days)
    {
        var total = (int)Math.Round(days * 24 * 60);
        return (total / 60, total % 60);
    }

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), ["dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // FR-D17: not in the future, not after the go-live date.
    public static string? PurchaseDateError(DateOnly date, DateOnly today, DateOnly? goLive)
    {
        if (date > today) return "Tanggal beli tidak boleh di masa depan.";
        if (goLive is { } g && date > g) return $"Tanggal beli setelah tanggal mulai pakai aplikasi ({g:dd/MM/yyyy}). Paket itu dibeli di aplikasi.";
        return null;
    }

    // FR-D16: END of the purchase day (23:59 WIB) + the package validity (Pengaturan → Harga).
    public static DateTime ExpiresAtUtc(DateOnly purchaseDate, int packageHours, IReadOnlyDictionary<int, int> validityHours)
    {
        var hours = validityHours.TryGetValue(packageHours, out var v) ? v : PriceRules.DefaultValidity[packageHours];
        return EndOfDayUtc(purchaseDate).AddHours(hours);
    }

    // 23:59:59 WIB of that date, as UTC.
    public static DateTime EndOfDayUtc(DateOnly date) =>
        PackageValidity.EndOfDayUtc(TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Unspecified), PackageValidity.Jakarta));

    // A typed expiry (the customer has proof): end of that day, needs a proof note, in the future, max 1 year ahead.
    public static string? TypedExpiryError(DateOnly date, string? proof, DateTime nowUtc)
    {
        if ((proof ?? "").Trim().Count(char.IsLetter) < 3) return "Tulis bukti / alasan tanggal habis (minimal 3 huruf).";
        var end = EndOfDayUtc(date);
        if (end <= nowUtc) return "Tanggal habis sudah lewat.";
        if (end > nowUtc.AddYears(1).AddDays(1)) return "Tanggal habis paling jauh 1 tahun dari sekarang.";
        return null;
    }

    public static string ExpiredText(DateTime expiresAtUtc) =>
        $"Sudah habis masa berlakunya ({Fmt.ToJakarta(expiresAtUtc):dd/MM/yyyy HH:mm}). Tidak bisa dipindahkan.";

    // "Budi Santoso" -> "budisantoso" (3–20 letters / digits).
    public static string AutoUsername(string name)
    {
        var u = new string(MemberRules.Normalize(name).Where(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)).ToArray());
        if (u.Length > 20) u = u[..20];
        return u.Length >= 3 ? u : (u + "member")[..Math.Max(3, Math.Min(20, u.Length + 6))];
    }

    // nanda -> nanda2, nanda3 ... (never longer than 20).
    public static string NextFreeUsername(string wanted, ICollection<string> taken)
    {
        if (!taken.Contains(wanted)) return wanted;
        for (var n = 2; ; n++)
        {
            var suffix = n.ToString();
            var candidate = (wanted.Length + suffix.Length > 20 ? wanted[..(20 - suffix.Length)] : wanted) + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    public static string NewTemporaryPassword() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public static string NameKey(string? name) => string.Join(' ', (name ?? "").Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // ================= old income (FR-D23) =================

    public static string MonthKey(int year, int month) => $"{year:0000}-{month:00}";

    // The months that can be typed: the last 24, up to the go-live month, never the future.
    // Go-live on the 1st: that month has no "before" days, so it is not offered.
    public static IReadOnlyList<(int Year, int Month)> AllowedMonths(DateOnly today, DateOnly? goLive)
    {
        var last = goLive is { } g ? (g.Day == 1 ? g.AddMonths(-1) : g) : today;
        if (new DateOnly(last.Year, last.Month, 1) > new DateOnly(today.Year, today.Month, 1)) last = today;
        var list = new List<(int, int)>();
        var m = new DateOnly(last.Year, last.Month, 1);
        for (var i = 0; i < 24; i++, m = m.AddMonths(-1)) list.Add((m.Year, m.Month));
        return list;
    }

    // "(tgl 1–17)" for the go-live month (go-live on the 18th: days 1–17 are before the app).
    public static string? GoLiveMonthNote(int year, int month, DateOnly? goLive) =>
        goLive is { } g && g.Year == year && g.Month == month && g.Day > 1 ? (g.Day == 2 ? "(tgl 1)" : $"(tgl 1–{g.Day - 1})") : null;

    // Rp1–999 is surely a typing mistake ("15000" typed as "15").
    public static string? AmountError(long? amount) =>
        amount is null or 0 ? null : amount < 0 ? "Jumlah tidak boleh minus." : amount < 1000 ? "Terlalu kecil (Rp1–999). Salah ketik? Tulis angka lengkap, contoh 15000000." : null;

    [GeneratedRegex(@"^(\d{1,3})(?::(\d{2}))?$")]
    private static partial Regex RemainingPattern();
}
