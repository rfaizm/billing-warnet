namespace Warnet.Core;

/// <summary>
/// The wallet numbers the owner can change in settings (PRD section 7).
/// All amounts of time are in minutes.
/// </summary>
public sealed record WalletRules(
    long MemberMinimumMinutes = 10 * 60,
    long TopUpMinimumMinutes = 3 * 60,
    int ExpiryDays = 30)
{
    public static readonly WalletRules Default = new();
}
