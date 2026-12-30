using Warnet.Core;

namespace Warnet.Core.Tests;

// Alur 12 Data Awal rules.
public class StartingDataRulesTests
{
    private static readonly IReadOnlyDictionary<int, int> Validity = PriceRules.DefaultValidity;   // 5=24, 10=48, 100=720 h

    private static DateTime Wib(int y, int m, int d, int h, int min, int s = 0) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, d, h, min, s), PackageValidity.Jakarta);

    [Theory]
    [InlineData(5, 2026, 12, 21)]     // bought 20 Dec: end of day + 24 h = 21 Dec 23:59:59
    [InlineData(10, 2026, 12, 22)]    // + 48 h
    [InlineData(100, 2027, 1, 19)]    // + 720 h (30 days)
    public void Expiry_is_end_of_the_purchase_day_plus_validity(int package, int y, int m, int d) =>
        Assert.Equal(Wib(y, m, d, 23, 59, 59), StartingDataRules.ExpiresAtUtc(new DateOnly(2026, 12, 20), package, Validity));

    [Fact]
    public void Expiry_follows_the_validity_from_settings()
    {
        var v = new Dictionary<int, int>(Validity) { [100] = 1440 };   // 60 days
        Assert.Equal(Wib(2027, 2, 18, 23, 59, 59), StartingDataRules.ExpiresAtUtc(new DateOnly(2026, 12, 20), 100, v));
    }

    [Fact]
    public void End_of_day_is_midnight_in_jakarta()
    {
        Assert.Equal(Wib(2026, 12, 20, 23, 59, 59), StartingDataRules.EndOfDayUtc(new DateOnly(2026, 12, 20)));
        Assert.Equal(new DateTime(2026, 12, 20, 16, 59, 59), StartingDataRules.EndOfDayUtc(new DateOnly(2026, 12, 20)));   // UTC
    }

    [Theory]
    [InlineData(100, 63, 30, true)]
    [InlineData(100, 100, 0, true)]
    [InlineData(100, 100, 1, false)]   // more than the package
    [InlineData(5, 0, 0, false)]       // nothing left
    [InlineData(5, 0, 1, true)]
    [InlineData(10, 3, 60, false)]     // minutes 0–59
    public void Remaining_must_fit_the_package(int package, int h, int m, bool ok) =>
        Assert.Equal(ok, StartingDataRules.RemainingError(package, h, m) is null);

    [Theory]
    [InlineData("63:30", 63, 30)]
    [InlineData(" 7:05 ", 7, 5)]
    [InlineData("100", 100, 0)]
    public void Remaining_text_is_hours_colon_minutes(string text, int h, int m) => Assert.Equal((h, m), StartingDataRules.ParseRemaining(text));

    [Theory]
    [InlineData("63.30")]
    [InlineData("63:5")]
    [InlineData("63:75")]
    [InlineData("abc")]
    [InlineData("")]
    public void Unclear_remaining_text_is_refused(string text) => Assert.Null(StartingDataRules.ParseRemaining(text));

    [Fact]
    public void A_real_excel_duration_cell_is_read()
    {
        Assert.Equal((63, 30), StartingDataRules.FromExcelDays(2.6458333333));
        Assert.Equal((0, 45), StartingDataRules.FromExcelDays(45 / 1440.0));
    }

    [Fact]
    public void Purchase_date_not_in_the_future_and_not_after_go_live()
    {
        var today = new DateOnly(2026, 12, 30);
        Assert.Null(StartingDataRules.PurchaseDateError(today, today, new DateOnly(2026, 12, 30)));
        Assert.NotNull(StartingDataRules.PurchaseDateError(today.AddDays(1), today, null));
        Assert.NotNull(StartingDataRules.PurchaseDateError(new DateOnly(2026, 12, 20), today, new DateOnly(2026, 12, 18)));
        Assert.Null(StartingDataRules.PurchaseDateError(new DateOnly(2026, 12, 18), today, new DateOnly(2026, 12, 18)));
    }

    [Fact]
    public void Typed_expiry_needs_proof_future_and_max_one_year()
    {
        var now = Wib(2026, 12, 30, 10, 0);
        Assert.NotNull(StartingDataRules.TypedExpiryError(new DateOnly(2027, 1, 10), "ok", now));          // proof too short
        Assert.Null(StartingDataRules.TypedExpiryError(new DateOnly(2027, 1, 10), "nota kasir", now));
        Assert.NotNull(StartingDataRules.TypedExpiryError(new DateOnly(2026, 12, 29), "nota kasir", now)); // already past
        Assert.Null(StartingDataRules.TypedExpiryError(new DateOnly(2026, 12, 30), "nota kasir", now));    // ends tonight
        Assert.NotNull(StartingDataRules.TypedExpiryError(new DateOnly(2028, 1, 10), "nota kasir", now));
    }

    [Fact]
    public void Usernames_made_from_the_name_and_the_next_free_one()
    {
        Assert.Equal("budisantoso", StartingDataRules.AutoUsername("Budi Santoso"));
        Assert.Equal("nanda", StartingDataRules.AutoUsername("  Nanda! "));
        Assert.True(StartingDataRules.AutoUsername("Al").Length >= 3);
        Assert.Equal("nanda2", StartingDataRules.NextFreeUsername("nanda", new HashSet<string> { "nanda" }));
        Assert.Equal("nanda3", StartingDataRules.NextFreeUsername("nanda", new HashSet<string> { "nanda", "nanda2" }));
        Assert.Equal(20, StartingDataRules.NextFreeUsername("abcdefghijklmnopqrst", new HashSet<string> { "abcdefghijklmnopqrst" }).Length);
    }

    [Fact]
    public void Old_income_months_up_to_go_live_never_the_future()
    {
        var today = new DateOnly(2026, 12, 30);
        var mid = StartingDataRules.AllowedMonths(today, new DateOnly(2026, 12, 18));
        Assert.Equal((2026, 12), mid[0]);
        Assert.Equal(24, mid.Count);
        Assert.Equal((2025, 1), mid[^1]);
        Assert.Equal((2026, 11), StartingDataRules.AllowedMonths(today, new DateOnly(2026, 12, 1))[0]);   // go-live on the 1st
        Assert.Equal((2026, 12), StartingDataRules.AllowedMonths(today, new DateOnly(2027, 3, 5))[0]);   // never the future
        Assert.Equal("(tgl 1–17)", StartingDataRules.GoLiveMonthNote(2026, 12, new DateOnly(2026, 12, 18)));
        Assert.Null(StartingDataRules.GoLiveMonthNote(2026, 11, new DateOnly(2026, 12, 18)));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0L, true)]
    [InlineData(999L, false)]
    [InlineData(1000L, true)]
    [InlineData(-5L, false)]
    public void Tiny_amounts_are_typing_mistakes(long? amount, bool ok) => Assert.Equal(ok, StartingDataRules.AmountError(amount) is null);
}
