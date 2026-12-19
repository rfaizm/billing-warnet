using System.Globalization;

namespace Warnet.Operator;

// Show money and time the Indonesian way. Database keeps UTC; screen shows Jakarta time.
public static class Fmt
{
    public static readonly CultureInfo Id = new("id-ID");
    private static readonly TimeZoneInfo Jakarta = FindJakarta();

    // 605000 -> "Rp605.000"
    public static string Rp(long amount) => "Rp" + amount.ToString("N0", Id);

    public static DateTime ToJakarta(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Jakarta);

    // "07:00"
    public static string Time(DateTime utc) => ToJakarta(utc).ToString("HH:mm", Id);

    // "Senin, 07 Des 2026 · 07:00"
    public static string DateAndTime(DateTime utc) => ToJakarta(utc).ToString("dddd, dd MMM yyyy · HH:mm", Id);

    private static TimeZoneInfo FindJakarta()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Jakarta"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
    }
}
