namespace Warnet.Core;

// Rules for the hour picker on screen (no prices here).
public static class HourInput
{
    // Quick buttons. 1, 5 and 10 are real packages; the rest are mixes (e.g. 6 = 5 + 1).
    public static readonly int[] QuickHours = [1, 2, 3, 5, 6, 8, 10, 12];

    public static bool IsPackage(int hours) => hours is 1 or 5 or 10;

    // Text typed by the operator -> hours 1..30. Letters are ignored. Empty -> null.
    public static int? Parse(string? text)
    {
        var digits = new string((text ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 0) return null;
        return int.TryParse(digits, out var n)
            ? Math.Clamp(n, PackagePricing.MinHours, PackagePricing.MaxHours)
            : PackagePricing.MaxHours; // a very long number
    }

    // + / − button: stay inside 1..30.
    public static int Step(int hours, int delta) =>
        Math.Clamp(hours + delta, PackagePricing.MinHours, PackagePricing.MaxHours);
}
