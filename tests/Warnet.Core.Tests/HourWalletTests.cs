using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class HourWalletTests
{
    private static readonly WalletRules Rules = WalletRules.Default;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero));

    // ---- Registration: minimum 10 h in one purchase ----

    [Fact]
    public void Register_with_10_hours_works()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        Assert.Equal(600, wallet.MinutesBalance);
        Assert.Equal(_clock.GetUtcNow(), wallet.LastTopUpAt);
    }

    [Fact]
    public void Register_with_less_than_10_hours_fails()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HourWallet.Register(599, _clock, Rules));
    }

    // ---- Top-up: minimum 3 h ----

    [Fact]
    public void TopUp_3_hours_adds_to_balance()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        wallet.TopUp(180, _clock);

        Assert.Equal(780, wallet.MinutesBalance);
    }

    [Fact]
    public void TopUp_less_than_3_hours_fails()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        Assert.Throws<ArgumentOutOfRangeException>(() => wallet.TopUp(179, _clock));
        Assert.Equal(600, wallet.MinutesBalance);
    }

    [Fact]
    public void Empty_wallet_for_new_class_accepts_3_hour_top_up()
    {
        var wallet = new HourWallet(Rules);

        wallet.TopUp(180, _clock);

        Assert.Equal(180, wallet.MinutesBalance);
    }

    [Fact]
    public void Rules_are_configurable()
    {
        var rules = new WalletRules(MemberMinimumMinutes: 300, TopUpMinimumMinutes: 60);

        var wallet = HourWallet.Register(300, _clock, rules);
        wallet.TopUp(60, _clock);

        Assert.Equal(360, wallet.MinutesBalance);
    }

    // ---- Per-minute deduction ----

    [Fact]
    public void Deduct_one_minute_removes_exactly_one_minute()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        wallet.Deduct(1, _clock);

        Assert.Equal(599, wallet.MinutesBalance);
    }

    [Fact]
    public void Deduct_more_than_balance_fails()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        Assert.Throws<InvalidOperationException>(() => wallet.Deduct(601, _clock));
        Assert.Equal(600, wallet.MinutesBalance);
    }

    [Fact]
    public void Deduct_negative_fails()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        Assert.Throws<ArgumentOutOfRangeException>(() => wallet.Deduct(-1, _clock));
    }

    // ---- Expiry: 30 days per wallet from last top-up ----

    [Fact]
    public void Wallet_is_not_expired_one_second_before_30_days()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        _clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));

        Assert.False(wallet.IsExpired(_clock));
    }

    [Fact]
    public void Wallet_expires_at_exactly_30_days()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        _clock.Advance(TimeSpan.FromDays(30));

        Assert.True(wallet.IsExpired(_clock));
    }

    [Fact]
    public void TopUp_resets_expiry_date()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);
        _clock.Advance(TimeSpan.FromDays(20));

        wallet.TopUp(180, _clock);
        _clock.Advance(TimeSpan.FromDays(20)); // 40 days after register, 20 after top-up

        Assert.False(wallet.IsExpired(_clock));
        Assert.Equal(_clock.GetUtcNow().AddDays(10), wallet.ExpiresAt);
    }

    [Fact]
    public void TopUp_on_one_wallet_does_not_renew_another()
    {
        var reguler = HourWallet.Register(600, _clock, Rules);
        var vip = new HourWallet(Rules);
        vip.TopUp(180, _clock);
        _clock.Advance(TimeSpan.FromDays(20));

        reguler.TopUp(180, _clock);
        _clock.Advance(TimeSpan.FromDays(10));

        Assert.False(reguler.IsExpired(_clock));
        Assert.True(vip.IsExpired(_clock));
    }

    [Fact]
    public void Expire_sets_balance_to_zero_and_returns_lost_minutes()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);
        wallet.Deduct(100, _clock);
        _clock.Advance(TimeSpan.FromDays(30));

        var lost = wallet.Expire(_clock);

        Assert.Equal(500, lost);
        Assert.Equal(0, wallet.MinutesBalance);
    }

    [Fact]
    public void Expire_before_expiry_does_nothing()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);

        Assert.Equal(0, wallet.Expire(_clock));
        Assert.Equal(600, wallet.MinutesBalance);
    }

    [Fact]
    public void Deduct_on_expired_wallet_fails()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);
        _clock.Advance(TimeSpan.FromDays(30));

        Assert.Throws<InvalidOperationException>(() => wallet.Deduct(1, _clock));
    }

    [Fact]
    public void TopUp_on_expired_wallet_needs_Expire_first()
    {
        var wallet = HourWallet.Register(600, _clock, Rules);
        _clock.Advance(TimeSpan.FromDays(31));

        Assert.Throws<InvalidOperationException>(() => wallet.TopUp(180, _clock));

        wallet.Expire(_clock);
        wallet.TopUp(180, _clock);

        Assert.Equal(180, wallet.MinutesBalance);
        Assert.False(wallet.IsExpired(_clock));
    }

    [Fact]
    public void New_empty_wallet_never_expires()
    {
        var wallet = new HourWallet(Rules);
        _clock.Advance(TimeSpan.FromDays(365));

        Assert.Null(wallet.ExpiresAt);
        Assert.False(wallet.IsExpired(_clock));
    }
}
