using System.Globalization;

namespace Warnet.Core;

// Show money and time the Indonesian way. Database keeps UTC; screen and ticket show Jakarta time.
public static class Fmt
{
    public static readonly CultureInfo Id = new("id-ID");

    // 605000 -> "Rp605.000"
    public static string Rp(long amount) => "Rp" + amount.ToString("N0", Id);

    public static DateTime ToJakarta(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), PackageValidity.Jakarta);

    // "07:00"
    public static string Time(DateTime utc) => ToJakarta(utc).ToString("HH':'mm", Id);

    // "Senin, 07 Des 2026 · 07:00"
    public static string DateAndTime(DateTime utc) => ToJakarta(utc).ToString("dddd, dd MMM yyyy · HH':'mm", Id);

    // "Sen 21 Des 11:40"
    public static string Short(DateTime utc) => ToJakarta(utc).ToString("ddd dd MMM HH':'mm", Id);

    // 3725 seconds -> "01:02:05". Over 24 hours keeps counting: 65 h -> "65:19:58" (members have big balances).
    public static string Clock(long seconds)
    {
        seconds = Math.Max(0, seconds);
        return $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }
}
