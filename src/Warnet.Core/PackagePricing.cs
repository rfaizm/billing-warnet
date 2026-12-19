namespace Warnet.Core;

// Prices for play-time packages. Money is in rupiah, stored as long.
public static class PackagePricing
{
    public const int MinHours = 1;
    public const int MaxHours = 30;

    // Package sizes in hours, biggest first. (100h package is not used here.)
    private static readonly int[] PackageSizes = [10, 5, 1];

    // Price of ONE package, for a seat class and package size.
    private static long PackagePrice(SeatClass cls, int packageHours) => (cls, packageHours) switch
    {
        (SeatClass.Regular, 1) => 8_000,
        (SeatClass.Regular, 5) => 35_000,
        (SeatClass.Regular, 10) => 65_000,
        (SeatClass.Premium, 1) => 10_000,
        (SeatClass.Premium, 5) => 45_000,
        (SeatClass.Premium, 10) => 85_000,
        (SeatClass.Vip, 1) => 14_000,
        (SeatClass.Vip, 5) => 65_000,
        (SeatClass.Vip, 10) => 125_000,
        _ => throw new ArgumentOutOfRangeException(nameof(packageHours))
    };

    // Split the hours into packages. Take the biggest package first (10h),
    // then 5h, then 1h. Example: 16 hours = 1x10h + 1x5h + 1x1h.
    public static IReadOnlyList<(int Hours, int Count)> SplitHours(int hours)
    {
        if (hours < MinHours || hours > MaxHours)
            throw new ArgumentOutOfRangeException(nameof(hours), $"Hours must be {MinHours}..{MaxHours}.");

        var parts = new List<(int Hours, int Count)>();
        foreach (var size in PackageSizes)
        {
            var count = hours / size;
            if (count > 0) parts.Add((size, count));
            hours %= size;
        }
        return parts;
    }

    // Total price = add up the price of every package from SplitHours.
    // Example: Vip 6 hours = 5h (65.000) + 1h (14.000) = 79.000.
    public static long PriceFor(SeatClass cls, int hours) =>
        SplitHours(hours).Sum(p => PackagePrice(cls, p.Hours) * p.Count);

    // Hours of the biggest package in the split. The validity period
    // (how many days the time can be used) follows this package.
    // Example: 11 hours -> 10h package.
    public static int BiggestPackageHours(int hours) => SplitHours(hours)[0].Hours;
}
