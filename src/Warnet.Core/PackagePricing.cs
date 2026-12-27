namespace Warnet.Core;

// Prices for play-time packages. Money is in rupiah, stored as long.
// The real prices live in the database (Package table). The list below is only
// the C3NeT default, used to fill the database the first time.
public static class PackagePricing
{
    public const int MinHours = 1;
    public const int MaxHours = 30;
    public const int MemberOnlyHours = 100; // 100h package: members only

    // Package sizes in hours, biggest first. (100h is not used for "choose your hours".)
    private static readonly int[] PackageSizes = [10, 5, 1];

    // Default C3NeT price list (from the posters).
    public static readonly IReadOnlyList<(SeatClass Class, int Hours, long Price)> DefaultPrices =
    [
        (SeatClass.Regular, 1, 8_000), (SeatClass.Regular, 5, 35_000), (SeatClass.Regular, 10, 65_000), (SeatClass.Regular, 100, 600_000),
        (SeatClass.Premium, 1, 10_000), (SeatClass.Premium, 5, 45_000), (SeatClass.Premium, 10, 85_000), (SeatClass.Premium, 100, 800_000),
        (SeatClass.Vip, 1, 14_000), (SeatClass.Vip, 5, 65_000), (SeatClass.Vip, 10, 125_000), (SeatClass.Vip, 100, 1_200_000),
    ];

    // Default prices of one class, as "hours -> price".
    public static IReadOnlyDictionary<int, long> DefaultPricesFor(SeatClass cls) =>
        DefaultPrices.Where(p => p.Class == cls).ToDictionary(p => p.Hours, p => p.Price);

    // Split the hours into packages. Take the biggest package first (10h),
    // then 5h, then 1h. Example: 16 hours = 1x10h + 1x5h + 1x1h.
    // Alur 11: a package that is not sold (Pengaturan → Harga) is skipped: sizes = the sold ones (1 Jam is always sold).
    public static IReadOnlyList<(int Hours, int Count)> SplitHours(int hours, IEnumerable<int>? sizes = null)
    {
        if (hours < MinHours || hours > MaxHours)
            throw new ArgumentOutOfRangeException(nameof(hours), $"Hours must be {MinHours}..{MaxHours}.");

        var use = sizes is null ? PackageSizes : PackageSizes.Where(s => s == 1 || sizes.Contains(s)).ToArray();
        var parts = new List<(int Hours, int Count)>();
        foreach (var size in use)
        {
            var count = hours / size;
            if (count > 0) parts.Add((size, count));
            hours %= size;
        }
        return parts;
    }

    // Total price = add up the price of every package from SplitHours.
    // prices = "hours -> price" of one class (from the database).
    // Example: Vip 6 hours = 5h (65.000) + 1h (14.000) = 79.000.
    public static long PriceFor(IReadOnlyDictionary<int, long> prices, int hours) =>
        SplitHours(hours, prices.Keys).Sum(p => prices[p.Hours] * p.Count);

    // Any purchase: 100 h is its own package (members only); 1..30 h uses the split.
    public static long PriceForPurchase(IReadOnlyDictionary<int, long> prices, int hours) =>
        hours == MemberOnlyHours ? prices[MemberOnlyHours] : PriceFor(prices, hours);

    // Text for screens/ledger: "100 Jam" or the split, e.g. "5 Jam + 1 Jam".
    public static string DescribePurchase(int hours, IEnumerable<int>? sizes = null) => hours == MemberOnlyHours ? "100 Jam" : Describe(hours, sizes);

    // Same, with the default C3NeT prices.
    public static long PriceFor(SeatClass cls, int hours) => PriceFor(DefaultPricesFor(cls), hours);

    // Hours of the biggest package in the split. The validity period
    // (how many days the time can be used) follows this package.
    // Example: 11 hours -> 10h package.
    public static int BiggestPackageHours(int hours, IEnumerable<int>? sizes = null) => SplitHours(hours, sizes)[0].Hours;

    // A hint only (never switch by itself): one bigger package that costs
    // the same or less. Example: Regular 9h = Rp67.000, but 10h = Rp65.000.
    public static (int Hours, long Price)? CheaperBiggerPackage(IReadOnlyDictionary<int, long> prices, int hours)
    {
        var price = PriceFor(prices, hours);
        foreach (var size in new[] { 5, 10 })
            if (size > hours && prices.TryGetValue(size, out var p) && p <= price)
                return (size, p);
        return null;
    }

    // Text for the split. Example: 12 -> "10 Jam + 2 × 1 Jam".
    public static string Describe(int hours, IEnumerable<int>? sizes = null) =>
        string.Join(" + ", SplitHours(hours, sizes).Select(p => p.Count == 1 ? $"{p.Hours} Jam" : $"{p.Count} × {p.Hours} Jam"));
}
