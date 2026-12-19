using Warnet.Core;

namespace Warnet.Core.Tests;

public class HourInputTests
{
    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 7 jam", 7)]
    [InlineData("0", 1)]      // below 1 -> 1
    [InlineData("31", 30)]    // above 30 -> 30
    [InlineData("99999999999", 30)]
    public void Parse_typed_hours(string text, int expected)
    {
        Assert.Equal(expected, HourInput.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("abc")]
    public void Parse_empty_is_null(string? text)
    {
        Assert.Null(HourInput.Parse(text));
    }

    [Theory]
    [InlineData(1, -1, 1)]
    [InlineData(30, 1, 30)]
    [InlineData(5, 1, 6)]
    public void Step_stays_in_range(int hours, int delta, int expected)
    {
        Assert.Equal(expected, HourInput.Step(hours, delta));
    }

    [Fact]
    public void Only_1_5_10_are_packages()
    {
        Assert.Equal([1, 5, 10], HourInput.QuickHours.Where(HourInput.IsPackage));
    }
}
