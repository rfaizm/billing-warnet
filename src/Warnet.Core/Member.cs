using System.Text.RegularExpressions;

namespace Warnet.Core;

public enum MemberStatus { Active, Blocked }

// A registered customer. Hours live in HourBatch rows with MemberId = this member.
public sealed class Member
{
    public int Id { get; private set; }
    public string Username { get; private set; } = "";      // lowercase, unique
    public string PasswordHash { get; private set; } = "";  // never the plain password
    public bool MustChangePassword { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public MemberStatus Status { get; private set; } = MemberStatus.Active;

    private Member() { } // for EF Core

    public Member(string username, string passwordHash, DateTime nowUtc, bool mustChangePassword = false)
    {
        Username = MemberRules.Normalize(username);
        PasswordHash = passwordHash;
        CreatedAtUtc = nowUtc;
        MustChangePassword = mustChangePassword;
    }

    public void ChangePassword(string newHash)
    {
        PasswordHash = newHash;
        MustChangePassword = false;
    }

    // Operator reset: a temporary password that must be changed at the next login.
    public void ResetPassword(string tempHash)
    {
        PasswordHash = tempHash;
        MustChangePassword = true;
    }
}

public static class MemberRules
{
    public const int MinPasswordLength = 4;
    private static readonly Regex UsernamePattern = new("^[a-z0-9._]{3,20}$");

    // "  Nanda " -> "nanda". Login does not care about upper/lower case.
    public static string Normalize(string? username) => (username ?? "").Trim().ToLowerInvariant();

    // null = OK, otherwise the message to show.
    public static string? UsernameError(string? username) =>
        UsernamePattern.IsMatch(Normalize(username))
            ? null
            : "Username 3–20 huruf kecil, angka, titik atau garis bawah (contoh: budi99).";

    public static string? PasswordError(string? password, string? repeat = null)
    {
        if ((password ?? "").Length < MinPasswordLength) return $"Password minimal {MinPasswordLength} karakter.";
        if (repeat is not null && repeat != password) return "Password dan ulangi password tidak sama.";
        return null;
    }

    // Packages that can be bought when registering (one payment).
    public static bool AllowedForRegistration(int hours) => hours is 10 or PackagePricing.MemberOnlyHours;
}

// Simple key/value settings (e.g. "MemberFeatureEnabled").
public sealed class Setting
{
    public const string MemberFeatureEnabled = "MemberFeatureEnabled";
    public const string OwnerPinHash = "OwnerPinHash";
    public const string FoodSeqCounter = "FoodSeqP";   // last P number (Alur 8)
    public const string QueueHoldSeconds = "QueueHoldSeconds";   // Alur 9: how long a PC is held for the queue
    public const string ReconnectWindowSeconds = "ReconnectWindowSeconds";   // Alur 10: "Koneksi putus" limit
    public const string AppLastAliveUtc = "AppLastAliveUtc";   // Alur 10: the app was running at this time (written every 10 s)
    public const string AppLastExit = "AppLastExit";           // Alur 10: "closed" / "crash" / "" (running)
    public const string FoodSeqPc = "FoodSeqM";        // last M number   // 6-digit owner PIN, hash only

    public string Key { get; private set; } = "";
    public string Value { get; private set; } = "";

    private Setting() { } // for EF Core

    public Setting(string key, string value)
    {
        Key = key;
        Value = value;
    }

    public void Set(string value) => Value = value;
}
