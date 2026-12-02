using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class LedgerEntryTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero));
    private readonly Guid _budi = Guid.NewGuid();
    private readonly Guid _andi = Guid.NewGuid();
    private readonly Guid _shift1 = Guid.NewGuid();
    private readonly Guid _shift2 = Guid.NewGuid();

    [Fact]
    public void Income_stores_all_fields()
    {
        var entry = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 45_000, _clock);

        Assert.Equal(_budi, entry.OperatorId);
        Assert.Equal(_shift1, entry.ShiftId);
        Assert.Equal(IncomeSource.BillingCash, entry.Source);
        Assert.Equal(45_000, entry.Amount);
        Assert.Equal(_clock.GetUtcNow(), entry.CreatedAt);
        Assert.Null(entry.VoidsEntryId);
        Assert.Null(entry.VoidReason);
    }

    [Fact]
    public void Income_of_zero_is_allowed_for_free_hours()
    {
        var entry = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 0, _clock);

        Assert.Equal(0, entry.Amount);
    }

    [Fact]
    public void Negative_income_fails()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, -1, _clock));
    }

    [Fact]
    public void Void_creates_new_counter_entry_with_reason()
    {
        var sale = LedgerEntry.Income(_budi, _shift1, IncomeSource.FnbQris, 15_000, _clock);
        _clock.Advance(TimeSpan.FromMinutes(5));

        var voidEntry = sale.Void("Salah input", _andi, _shift2, _clock);

        Assert.NotEqual(sale.Id, voidEntry.Id);
        Assert.Equal(-15_000, voidEntry.Amount);
        Assert.Equal(IncomeSource.FnbQris, voidEntry.Source);
        Assert.Equal(sale.Id, voidEntry.VoidsEntryId);
        Assert.Equal("Salah input", voidEntry.VoidReason);
        Assert.Equal(_andi, voidEntry.OperatorId);
        Assert.Equal(_shift2, voidEntry.ShiftId);
        Assert.Equal(_clock.GetUtcNow(), voidEntry.CreatedAt);
    }

    [Fact]
    public void Void_does_not_change_the_original()
    {
        var sale = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 45_000, _clock);

        sale.Void("Salah paket", _budi, _shift1, _clock);

        Assert.Equal(45_000, sale.Amount);
        Assert.Null(sale.VoidsEntryId);
        Assert.Null(sale.VoidReason);
    }

    [Fact]
    public void Original_plus_void_adds_up_to_zero()
    {
        var sale = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 45_000, _clock);
        var voidEntry = sale.Void("Salah paket", _budi, _shift1, _clock);

        Assert.Equal(0, sale.Amount + voidEntry.Amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Void_without_reason_fails(string reason)
    {
        var sale = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 45_000, _clock);

        Assert.Throws<ArgumentException>(() => sale.Void(reason, _budi, _shift1, _clock));
    }

    [Fact]
    public void Void_of_a_void_fails()
    {
        var sale = LedgerEntry.Income(_budi, _shift1, IncomeSource.BillingCash, 45_000, _clock);
        var voidEntry = sale.Void("Salah paket", _budi, _shift1, _clock);

        Assert.Throws<InvalidOperationException>(() => voidEntry.Void("Lagi", _budi, _shift1, _clock));
    }
}
