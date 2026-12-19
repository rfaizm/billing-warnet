using Warnet.Core;

namespace Warnet.Core.Tests;

public class ShiftTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Opening_cash_cannot_be_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Shift.Open(1, -1, T0));
    }

    [Fact]
    public void Expected_cash_adds_income_and_top_up_minus_withdraw_and_skips_voided()
    {
        var shift = Shift.Open(1, 200_000, T0);
        var moves = new[]
        {
            new CashMovement(CashMovementType.TopUp, 100_000),
            new CashMovement(CashMovementType.Withdraw, 500_000),
            new CashMovement(CashMovementType.Withdraw, 50_000, Voided: true),
        };

        // Billing Tunai 620.000 + F&B Tunai 185.000
        Assert.Equal(605_000, shift.CalculateExpectedCash(805_000, moves));
    }

    [Fact]
    public void Close_saves_difference_minus_means_short()
    {
        var shift = Shift.Open(1, 200_000, T0);
        shift.Close(countedCash: 595_000, expectedCash: 605_000, T0.AddHours(8));

        Assert.False(shift.IsOpen);
        Assert.Equal(-10_000, shift.Difference);
    }

    [Fact]
    public void Shift_cannot_be_closed_twice()
    {
        var shift = Shift.Open(1, 0, T0);
        shift.Close(0, 0, T0.AddHours(1));
        Assert.Throws<InvalidOperationException>(() => shift.Close(0, 0, T0.AddHours(2)));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Pin_warning_from_5_failed_attempts(int failures, bool warning)
    {
        var shift = Shift.Open(1, 0, T0);
        for (var i = 0; i < failures; i++) shift.RecordFailedPin();
        Assert.Equal(warning, shift.HasPinWarning);
    }

    [Fact]
    public void Decide_after_login()
    {
        var budisShift = Shift.Open(operatorId: 1, 0, T0);

        Assert.Equal(AfterLogin.OpenNewShift, ShiftRules.Decide(null, 1));
        Assert.Equal(AfterLogin.ContinueShift, ShiftRules.Decide(budisShift, 1));
        Assert.Equal(AfterLogin.BlockedByOtherShift, ShiftRules.Decide(budisShift, 2));
    }
}
