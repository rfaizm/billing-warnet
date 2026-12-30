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
    // Alur 12: the customer's name / phone (Data Awal), and the first time the member really got in (null = never).
    public string? FullName { get; private set; }
    public string? Phone { get; private set; }
    public DateTime? FirstLoginAtUtc { get; private set; }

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

    public void SetContact(string? fullName, string? phone)
    {
        if (!string.IsNullOrWhiteSpace(fullName)) FullName = fullName.Trim();
        if (!string.IsNullOrWhiteSpace(phone)) Phone = phone.Trim();
    }

    public void MarkLoggedIn(DateTime nowUtc) => FirstLoginAtUtc ??= nowUtc;

    // Alur 12 void: an account made by a wrong Data Awal entry and never used. The username becomes free again;
    // the account stays (blocked, renamed) so the voided entry and the log remain readable.
    public void FreeUsername(int entryId)
    {
        Username = $"{Username}#batal{entryId}";
        Status = MemberStatus.Blocked;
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
    public const string AppLastExit = "AppLastExit";             // Alur 10: "closed" / "crash" / "" (running)
    // Alur 11
    public const string SetupDone = "SetupDone";                 // the first-setup wizard was finished
    public const string GoLiveDate = "GoLiveDate";               // "2026-12-27"
    public const string PackageValidity = "PackageValidity";     // "5=24;10=48;100=720"
    public const string WarningMinutes = "WarningMinutes";       // "10,5,1"
    public const string GraceSeconds = "GraceSeconds";           // "30"
    public const string MidtransMode = "MidtransMode";           // "sandbox" / "production"
    public const string MidtransKey = "MidtransKey";             // DPAPI-protected (base64), never plain
    public const string PrinterConfig = "PrinterConfig";         // JSON (USB name / LAN ip:port, width)
    public const string BackupFolder = "BackupFolder";
    public const string LastBackupUtc = "LastBackupUtc";
    public const string LastBackupError = "LastBackupError";
    public const string Banner = "Banner";                       // JSON (text, on, image file)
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
