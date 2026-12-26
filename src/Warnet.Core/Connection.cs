namespace Warnet.Core;

// Alur 10: a PC that lost its connection to the server (LAN), the operator app being closed, the internet being down.
public static class ConnectionRules
{
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(5);   // the PC says "still here" every 5 s (offline after 15 s)
    public const int DefaultWindowSeconds = 10 * 60;
    public static readonly int[] WindowSecondsOptions = [5 * 60, 10 * 60, 15 * 60, 30 * 60];
    public static readonly TimeSpan ReplacementValidity = TimeSpan.FromHours(24);

    // After the app starts, PCs need a few seconds to connect again: not shown as "Terputus" before this.
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(30);

    public const string ReconnectedText = "Tersambung lagi. Waktu kamu tidak berkurang.";
    public const string StillConnectedText = "PC sudah tersambung lagi. Sesi tetap jalan, tidak ada yang diubah.";

    public static string LostTooLongText(bool ticket) =>
        $"Koneksi terputus terlalu lama. Sisa waktu kamu sudah disimpan di {(ticket ? "tiket" : "akun member")}. Silakan login lagi.";

    public static bool WindowAllowed(int seconds) => WindowSecondsOptions.Contains(seconds);

    // What happens when the window passes: member / ticket -> the session ends (time saved);
    // a guest without ticket -> "Perlu keputusan" (the operator decides; nothing ends by itself).
    public static bool EndsAtLimit(PcSession s) => s.TicketId is not null || s.MemberId is not null;

    public static bool WindowPassed(PcSession s, DateTime nowUtc, int windowSeconds) =>
        s.DisconnectedAtUtc is { } since && (nowUtc - since).TotalSeconds >= windowSeconds;

    public static bool NeedsDecision(PcSession s, DateTime nowUtc, int windowSeconds) =>
        s.IsRunning && !EndsAtLimit(s) && WindowPassed(s, nowUtc, windowSeconds);
}
