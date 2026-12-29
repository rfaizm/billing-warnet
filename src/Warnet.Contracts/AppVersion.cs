namespace Warnet.Contracts;

// Alur 11: the app version (Directory.Build.props <Version>, the same for every project).
public static class AppVersion
{
    public static string Text { get; } = Format(typeof(AppVersion).Assembly.GetName().Version);

    public static string Format(Version? v) => v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    // -1 / 0 / 1. Unknown text counts as 0.0.0 (an old agent that sends no version).
    public static int Compare(string? a, string? b) => Parse(a).CompareTo(Parse(b));

    public static Version Parse(string? text) =>
        Version.TryParse((text ?? "").Split('-', '+')[0], out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);
}
