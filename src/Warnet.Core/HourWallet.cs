namespace Warnet.Core;

/// <summary>
/// A member's hour balance for ONE PC class (PRD FR-M1..M8).
/// The balance is stored in whole minutes.
/// </summary>
public sealed class HourWallet
{
    private readonly WalletRules _rules;

    public long MinutesBalance { get; private set; }

    /// <summary>When the last top-up happened (UTC). Null = never topped up.</summary>
    public DateTimeOffset? LastTopUpAt { get; private set; }

    /// <summary>LastTopUpAt + ExpiryDays. Null = never topped up.</summary>
    public DateTimeOffset? ExpiresAt => LastTopUpAt?.AddDays(_rules.ExpiryDays);

    /// <summary>Makes an empty wallet, e.g. a second PC class for an existing member.</summary>
    public HourWallet(WalletRules rules)
    {
        _rules = rules;
    }

    /// <summary>
    /// New member registration: the minimum (10 h) must come in this ONE purchase (FR-M3).
    /// </summary>
    public static HourWallet Register(long minutes, TimeProvider clock, WalletRules rules)
    {
        if (minutes < rules.MemberMinimumMinutes)
            throw new ArgumentOutOfRangeException(nameof(minutes),
                $"Registration needs at least {rules.MemberMinimumMinutes} minutes in one purchase.");

        var wallet = new HourWallet(rules);
        wallet.AddMinutes(minutes, clock);
        return wallet;
    }

    /// <summary>Existing member buys more hours (FR-M4). Resets the expiry date (FR-M5).</summary>
    public void TopUp(long minutes, TimeProvider clock)
    {
        if (minutes < _rules.TopUpMinimumMinutes)
            throw new ArgumentOutOfRangeException(nameof(minutes),
                $"Top-up needs at least {_rules.TopUpMinimumMinutes} minutes.");

        // Expired hours must be recorded as an expiry event first (FR-M6),
        // otherwise this top-up would silently "save" them.
        if (IsExpired(clock) && MinutesBalance > 0)
            throw new InvalidOperationException("Wallet is expired. Call Expire() before topping up.");

        AddMinutes(minutes, clock);
    }

    /// <summary>
    /// Takes used minutes from the balance (FR-M8). The caller counts only FULL minutes
    /// (59 seconds = 0 minutes), so there is no rounding up.
    /// </summary>
    public void Deduct(long minutes, TimeProvider clock)
    {
        if (minutes < 0)
            throw new ArgumentOutOfRangeException(nameof(minutes), "Cannot deduct a negative amount.");
        if (IsExpired(clock))
            throw new InvalidOperationException("Wallet is expired.");
        if (minutes > MinutesBalance)
            throw new InvalidOperationException("Not enough minutes in the wallet.");

        MinutesBalance -= minutes;
    }

    public bool IsExpired(TimeProvider clock) =>
        ExpiresAt is { } expiresAt && clock.GetUtcNow() >= expiresAt;

    /// <summary>
    /// If expired: sets the balance to 0 and returns how many minutes were lost,
    /// so the caller can record the expiry event (FR-M6). Otherwise returns 0.
    /// </summary>
    public long Expire(TimeProvider clock)
    {
        if (!IsExpired(clock))
            return 0;

        var lost = MinutesBalance;
        MinutesBalance = 0;
        return lost;
    }

    private void AddMinutes(long minutes, TimeProvider clock)
    {
        MinutesBalance += minutes;
        LastTopUpAt = clock.GetUtcNow();
    }
}
