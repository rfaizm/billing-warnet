namespace Warnet.Core;

// Alur 6: one remote action on one PC ("RIWAYAT PC INI"). Never changed or deleted.
public sealed class PcActionLog
{
    public long Id { get; private set; }
    public int PcId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int OperatorId { get; private set; }
    public string Action { get; private set; } = "";
    public string? Detail { get; private set; }

    private PcActionLog() { } // for EF Core

    public PcActionLog(int pcId, DateTime atUtc, int operatorId, string action, string? detail = null)
    {
        PcId = pcId;
        AtUtc = atUtc;
        OperatorId = operatorId;
        Action = action;
        Detail = detail;
    }
}

public static class PcActions
{
    public const string AddTime = "Tambah waktu";
    public const string SubtractTime = "Kurangi waktu";
    public const string Pause = "Kunci";
    public const string Resume = "Buka kunci";
    public const string ForceLogout = "Logout paksa";
    public const string Restart = "Restart";
    public const string Shutdown = "Matikan";
    public const string MovedOut = "Pindah ke PC lain";
    public const string MovedIn = "Pindahan dari PC lain";
    public const string NeedsCheck = "Perlu dicek";
    public const string MarkedOk = "Tandai OK";
    public const string BlockApp = "Blokir aplikasi";
    public const string UnblockApp = "Buka blokir";
    public const string Wake = "Nyalakan PC";
    public const string WaitingSold = "Sesi tunggu dijual";
    public const string WaitingStarted = "PC menyala, sesi mulai";
    public const string WaitingCancelled = "Batal, uang kembali";
    public const string EndedDisconnected = "Akhiri sesi (koneksi putus)";   // Alur 10
    public const string ReplacementTicket = "Jadikan tiket";
}

// An app that is closed on ALL customer PCs, e.g. "steam.exe".
public sealed class BlockedApp
{
    public int Id { get; private set; }
    public string ExeName { get; private set; } = "";
    public DateTime AddedAtUtc { get; private set; }
    public int OperatorId { get; private set; }

    private BlockedApp() { } // for EF Core

    public BlockedApp(string exeName, DateTime nowUtc, int operatorId)
    {
        ExeName = AppNames.Normalize(exeName);
        AddedAtUtc = nowUtc;
        OperatorId = operatorId;
    }
}

public static class AppNames
{
    // Windows and our own programs: never blocked (the PC or the lock screen would break).
    public static readonly HashSet<string> Protected =
    [
        "explorer.exe", "svchost.exe", "csrss.exe", "winlogon.exe", "dwm.exe", "lsass.exe", "services.exe", "smss.exe",
        "wininit.exe", "fontdrvhost.exe", "sihost.exe", "ctfmon.exe", "conhost.exe", "runtimebroker.exe", "system",
        "warnet.agent.ui.exe", "warnet.agent.service.exe"
    ];

    // "Steam" / "steam.exe " -> "steam.exe"
    public static string Normalize(string name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant();
        return n.Length == 0 || n.EndsWith(".exe") ? n : n + ".exe";
    }

    public static string? BlockError(string name)
    {
        var n = Normalize(name);
        if (n.Length == 0) return "Nama aplikasi kosong.";
        if (Protected.Contains(n) || n.StartsWith("warnet.")) return $"{n} adalah aplikasi sistem / Warnet. Tidak boleh diblokir.";
        return null;
    }
}

// "Atur Waktu": free time added or taken away by the operator.
public static class TimeAdjust
{
    public static readonly int[] Steps = [15, 30, 60, 120];
    public const int PinAboveMinutes = 30;                 // adding more than 30 min needs the owner PIN
    public static readonly TimeSpan FreeValidity = TimeSpan.FromHours(24);

    public const string Compensation = "Kompensasi PC error";
    public const string Promo = "Promo";
    public const string WrongInput = "Salah input";
    public const string Other = "Lainnya";
    public static readonly string[] Reasons = [Compensation, Promo, WrongInput, Other];

    public static bool NeedsPin(int minutes) => minutes > PinAboveMinutes;

    public static string? Error(int minutes, string? reason, string? note)
    {
        if (!Steps.Contains(Math.Abs(minutes))) return "Pilih 15, 30, 60, atau 120 menit.";
        return ReasonError(Reasons, Other, reason, note, "Pilih alasan.");
    }

    // "Kompensasi PC error" / "Lainnya (lampu mati)"
    public static string Text(string reason, string? note) =>
        string.IsNullOrWhiteSpace(note) ? reason : $"{reason} ({note.Trim()})";

    internal static string? ReasonError(string[] reasons, string other, string? reason, string? note, string pick)
    {
        if (reason is null || !reasons.Contains(reason)) return pick;
        if (reason == other && (note ?? "").Trim().Length < 3) return "Tulis catatan (minimal 3 huruf).";
        return null;
    }
}

// "Pindah PC": why the customer moves.
public static class MoveReasons
{
    public const string Broken = "PC rusak";              // the old PC becomes "Perlu dicek"
    public const string CustomerRequest = "Permintaan pelanggan";
    public const string Other = "Lainnya";
    public static readonly string[] All = [Broken, CustomerRequest, Other];

    public static string? Error(string? reason, string? note) =>
        TimeAdjust.ReasonError(All, Other, reason, note, "Pilih alasan pindah.");
}

// Alur 6d "Nyalakan PC": the standard Wake-on-LAN magic packet.
public static class WakeOnLanPacket
{
    public static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(3);   // after this: "PC tidak merespons" / "Tidak menyala"

    // "aa:bb:cc:dd:ee:ff" / "AA-BB-CC-DD-EE-FF" / "AABBCCDDEEFF" -> "AA-BB-CC-DD-EE-FF". null when not a MAC.
    public static string? Normalize(string? mac)
    {
        var hex = new string((mac ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12 || hex == "000000000000") return null;
        return string.Join("-", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    // 6 bytes 0xFF, then the 6-byte MAC 16 times = 102 bytes.
    public static byte[] Build(string mac)
    {
        var m = Normalize(mac) ?? throw new ArgumentException("Bukan alamat MAC.", nameof(mac));
        var bytes = m.Split('-').Select(h => Convert.ToByte(h, 16)).ToArray();
        return [.. Enumerable.Repeat((byte)0xFF, 6), .. Enumerable.Range(0, 16).SelectMany(_ => bytes)];
    }
}
