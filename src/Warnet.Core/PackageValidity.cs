namespace Warnet.Core;

// Until when bought hours can be used. Computed ONCE, when the hours are bought.
public static class PackageValidity
{
    // The warnet is in Indonesia (WIB). Stored times are UTC; "end of day" is in Jakarta time.
    public static readonly TimeZoneInfo Jakarta = FindJakarta();

    // 1h -> 23:59 today (Jakarta), 5h -> +24h, 10h -> +48h, 100h -> +720h (30 days).
    // Alur 11: validity of 5 / 10 / 100 Jam can be changed in Pengaturan → Harga (shared by all classes).
    public static DateTime ExpiresAtUtc(int packageHours, DateTime purchasedUtc, IReadOnlyDictionary<int, int> validityHours) =>
        packageHours == 1 ? EndOfDayUtc(purchasedUtc)
        : validityHours.TryGetValue(packageHours, out var h) ? purchasedUtc.AddHours(h) : ExpiresAtUtc(packageHours, purchasedUtc);

    public static DateTime ExpiresAtUtc(int packageHours, DateTime purchasedUtc) => packageHours switch
    {
        1 => EndOfDayUtc(purchasedUtc),
        5 => purchasedUtc.AddHours(24),
        10 => purchasedUtc.AddHours(48),
        100 => purchasedUtc.AddHours(720),
        _ => throw new ArgumentOutOfRangeException(nameof(packageHours), "Unknown package.")
    };

    // "Choose your hours": ALL the hours follow the biggest package in the split.
    // 11h -> 10h rule (+48h), 6h -> 5h rule (+24h), 3h -> 1h rule (end of day).
    public static DateTime ForChosenHoursUtc(int hours, DateTime purchasedUtc) =>
        ExpiresAtUtc(PackagePricing.BiggestPackageHours(hours), purchasedUtc);

    // Any purchase: 100 h package (members) -> 30 days; 1..30 h -> the "choose your hours" rule.
    public static DateTime ForPurchaseUtc(int hours, DateTime purchasedUtc) =>
        hours == PackagePricing.MemberOnlyHours ? ExpiresAtUtc(hours, purchasedUtc) : ForChosenHoursUtc(hours, purchasedUtc);

    // With the sold package sizes and the validity from Pengaturan → Harga.
    public static DateTime ForPurchaseUtc(int hours, DateTime purchasedUtc, IEnumerable<int> soldSizes, IReadOnlyDictionary<int, int> validityHours) =>
        ExpiresAtUtc(hours == PackagePricing.MemberOnlyHours ? hours : PackagePricing.BiggestPackageHours(hours, soldSizes), purchasedUtc, validityHours);

    // 23:59:59 of the same Jakarta day, as UTC.
    public static DateTime EndOfDayUtc(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Jakarta);
        var endLocal = DateTime.SpecifyKind(local.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(endLocal, Jakarta);
    }

    private static TimeZoneInfo FindJakarta()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Jakarta"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
    }
}
