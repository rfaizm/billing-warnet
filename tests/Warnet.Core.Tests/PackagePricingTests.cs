using Warnet.Core;

namespace Warnet.Core.Tests;

public class PackagePricingTests
{
    [Theory]
    [InlineData(SeatClass.Vip, 6, 79_000)]
    [InlineData(SeatClass.Vip, 3, 42_000)]
    [InlineData(SeatClass.Regular, 12, 81_000)]
    [InlineData(SeatClass.Vip, 11, 139_000)]
    [InlineData(SeatClass.Regular, 9, 67_000)]
    public void PriceFor_returns_sum_of_packages(SeatClass cls, int hours, long expected)
    {
        Assert.Equal(expected, PackagePricing.PriceFor(cls, hours));
    }

    [Fact]
    public void SplitHours_16_is_10_plus_5_plus_1()
    {
        Assert.Equal(new[] { (10, 1), (5, 1), (1, 1) },PackagePricing.SplitHours(16));
    }

    [Theory]
    [InlineData(11, 10)]
    [InlineData(6, 5)]
    [InlineData(3, 1)]
    public void BiggestPackageHours_returns_first_part(int hours, int expected)
    {
        Assert.Equal(expected, PackagePricing.BiggestPackageHours(hours));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    public void Invalid_hours_throw(int hours)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PackagePricing.SplitHours(hours));
    }
}
