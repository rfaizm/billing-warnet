using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class ShiftTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero));
    private readonly Guid _budi = Guid.NewGuid();

    private LedgerEntry Cash(Shift shift, long amount) =>
        LedgerEntry.Income(_budi, shift.Id, IncomeSource.BillingCash, amount, _clock);

    [Fact]
    public void Exact_count_has_zero_difference()
    {
        var shift = new Shift(_budi, openingCash: 200_000, _clock);
        var entries = new[] { Cash(shift, 45_000), Cash(shift, 15_000) };

        shift.Close(countedCash: 260_000, entries, _clock);

        Assert.Equal(260_000, shift.ExpectedCash);
        Assert.Equal(260_000, shift.CountedCash);
        Assert.Equal(0, shift.Difference);
    }

    [Fact]
    public void Too_little_cash_gives_negative_difference()
    {
        var shift = new Shift(_budi, 200_000, _clock);

        shift.Close(190_000, [Cash(shift, 45_000)], _clock);

        Assert.Equal(-55_000, shift.Difference);
    }

    [Fact]
    public void Too_much_cash_gives_positive_difference()
    {
        var shift = new Shift(_budi, 200_000, _clock);

        shift.Close(250_000, [Cash(shift, 45_000)], _clock);

        Assert.Equal(5_000, shift.Difference);
    }

    [Fact]
    public void Qris_entries_are_not_expected_in_the_drawer()
    {
        var shift = new Shift(_budi, 100_000, _clock);
        var entries = new[]
        {
            Cash(shift, 10_000),
            LedgerEntry.Income(_budi, shift.Id, IncomeSource.BillingQris, 45_000, _clock),
            LedgerEntry.Income(_budi, shift.Id, IncomeSource.FnbQris, 20_000, _clock),
            LedgerEntry.Income(_budi, shift.Id, IncomeSource.FnbCash, 5_000, _clock),
        };

        shift.Close(115_000, entries, _clock);

        Assert.Equal(115_000, shift.ExpectedCash);
        Assert.Equal(0, shift.Difference);
    }

    [Fact]
    public void Entries_of_other_shifts_are_ignored()
    {
        var shift = new Shift(_budi, 100_000, _clock);
        var otherShift = new Shift(_budi, 0, _clock);

        shift.Close(110_000, [Cash(shift, 10_000), Cash(otherShift, 99_000)], _clock);

        Assert.Equal(110_000, shift.ExpectedCash);
    }

    [Fact]
    public void Voided_cash_sale_is_not_expected_in_the_drawer()
    {
        var shift = new Shift(_budi, 100_000, _clock);
        var sale = Cash(shift, 45_000);
        var voidEntry = sale.Void("Salah paket", _budi, shift.Id, _clock);

        shift.Close(100_000, [sale, voidEntry], _clock);

        Assert.Equal(100_000, shift.ExpectedCash);
        Assert.Equal(0, shift.Difference);
    }

    [Fact]
    public void Close_stores_close_time()
    {
        var shift = new Shift(_budi, 0, _clock);
        _clock.Advance(TimeSpan.FromHours(8));

        shift.Close(0, [], _clock);

        Assert.True(shift.IsClosed);
        Assert.Equal(_clock.GetUtcNow(), shift.ClosedAt);
    }

    [Fact]
    public void Closing_twice_fails()
    {
        var shift = new Shift(_budi, 0, _clock);
        shift.Close(0, [], _clock);

        Assert.Throws<InvalidOperationException>(() => shift.Close(0, [], _clock));
    }

    [Fact]
    public void Negative_counted_cash_fails()
    {
        var shift = new Shift(_budi, 0, _clock);

        Assert.Throws<ArgumentOutOfRangeException>(() => shift.Close(-1, [], _clock));
        Assert.False(shift.IsClosed);
    }

    [Fact]
    public void Negative_opening_cash_fails()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Shift(_budi, -1, _clock));
    }
}
