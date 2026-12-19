using Warnet.Core;

namespace Warnet.Core.Tests;

public class MemberRulesTests
{
    [Theory]
    [InlineData("budi99")]
    [InlineData("Nanda")]       // stored lowercase -> ok
    [InlineData("a.b_c")]
    [InlineData("abc")]
    [InlineData("abcdefghij0123456789")]
    public void Good_usernames(string name) => Assert.Null(MemberRules.UsernameError(name));

    [Theory]
    [InlineData("ab")]          // too short
    [InlineData("abcdefghij01234567890")] // 21: too long
    [InlineData("budi 99")]     // space
    [InlineData("budi-99")]     // dash
    [InlineData("")]
    public void Bad_usernames(string name) => Assert.NotNull(MemberRules.UsernameError(name));

    [Fact]
    public void Username_is_stored_lowercase_and_trimmed() => Assert.Equal("nanda", MemberRules.Normalize("  NanDa "));

    [Fact]
    public void Password_rules()
    {
        Assert.Equal("Password minimal 4 karakter.", MemberRules.PasswordError("123"));
        Assert.Equal("Password dan ulangi password tidak sama.", MemberRules.PasswordError("1234", "1235"));
        Assert.Null(MemberRules.PasswordError("1234", "1234"));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(100, true)]
    [InlineData(5, false)]
    [InlineData(1, false)]
    public void Only_10_and_100_hours_for_registration(int hours, bool ok) =>
        Assert.Equal(ok, MemberRules.AllowedForRegistration(hours));

    [Fact]
    public void Hundred_hours_price_and_30_days_validity()
    {
        var prices = PackagePricing.DefaultPricesFor(SeatClass.Regular);
        var now = new DateTime(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(600_000, PackagePricing.PriceForPurchase(prices, 100));
        Assert.Equal(now.AddHours(720), PackageValidity.ForPurchaseUtc(100, now));
        Assert.Equal(PackageValidity.ForChosenHoursUtc(6, now), PackageValidity.ForPurchaseUtc(6, now));
    }

    [Fact]
    public void Expired_batch_loses_its_minutes()
    {
        var now = new DateTime(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);
        var b = HourBatch.DevSeed(1, 1, 10, 200, now.AddMinutes(30), now);
        Assert.Equal(0, b.ExpireIfDue(now.AddMinutes(29)));
        Assert.Equal(200, b.ExpireIfDue(now.AddMinutes(30)));
        Assert.Equal(0, b.MinutesBalance);
    }
}

public class ClockFormatTests
{
    [Theory]
    [InlineData(3725, "01:02:05")]
    [InlineData(235198, "65:19:58")]   // more than 24 hours
    [InlineData(-5, "00:00:00")]
    public void Clock_counts_hours_past_24(long seconds, string expected) => Assert.Equal(expected, Fmt.Clock(seconds));
}
