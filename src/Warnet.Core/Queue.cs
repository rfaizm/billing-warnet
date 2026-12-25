namespace Warnet.Core;

// Alur 9 "Antrean": people waiting for a PC of a class.
// Menunggu -> Dipanggil (a PC is held) -> Datang (at the counter) -> Selesai (session started on that PC).
// Dipanggil / Datang and the time runs out (or "Lewati") -> Terlewat. "Hapus" -> Dihapus. Rows are never deleted.
public enum QueueStatus { Waiting, Called, Arrived, Done, Missed, Removed }

public enum QueueSource { WalkIn, WhatsApp }

public sealed class QueueEntry
{
    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public string? Phone { get; private set; }         // digits only; never shown on the TV
    public int PcClassId { get; private set; }
    public QueueSource Source { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime QueuedAtUtc { get; private set; }  // "Menunggu n mnt" (reset by "Masukkan lagi")
    public long Order { get; private set; }            // smaller = earlier in line (per class)
    public QueueStatus Status { get; private set; }
    public int? PcId { get; private set; }             // the held PC (kept after Selesai / Terlewat for history)
    public DateTime? HoldUntilUtc { get; private set; }
    public bool Extended { get; private set; }         // "+5 menit" used for this call
    public int OperatorId { get; private set; }        // who added the person
    public DateTime? EndedAtUtc { get; private set; }  // Selesai / Terlewat / Dihapus
    public string? EndNote { get; private set; }

    private QueueEntry() { } // for EF Core

    public QueueEntry(string name, string? phone, int pcClassId, QueueSource source, long order, DateTime nowUtc, int operatorId)
    {
        Name = QueueRules.NormalizeName(name);
        Phone = QueueRules.NormalizePhone(phone);
        PcClassId = pcClassId;
        Source = source;
        Order = order;
        CreatedAtUtc = nowUtc;
        QueuedAtUtc = nowUtc;
        OperatorId = operatorId;
        Status = QueueStatus.Waiting;
    }

    public bool IsActive => Status is QueueStatus.Waiting or QueueStatus.Called or QueueStatus.Arrived;
    public bool HoldsPc => Status is QueueStatus.Called or QueueStatus.Arrived;

    public long SecondsLeft(DateTime nowUtc) =>
        HoldUntilUtc is { } until ? Math.Max(0, (long)Math.Ceiling((until - nowUtc).TotalSeconds)) : 0;

    // A free PC is held for this person.
    public void Call(int pcId, DateTime nowUtc, int holdSeconds)
    {
        Need(Status == QueueStatus.Waiting, "Orang ini tidak sedang menunggu.");
        Status = QueueStatus.Called;
        PcId = pcId;
        HoldUntilUtc = nowUtc.AddSeconds(holdSeconds);
        Extended = false;
    }

    // "SUDAH DATANG": the PC is guarded again for a full hold time; selling on it is allowed now.
    public void Arrive(DateTime nowUtc, int holdSeconds)
    {
        Need(Status == QueueStatus.Called, "Orang ini tidak sedang dipanggil.");
        Status = QueueStatus.Arrived;
        HoldUntilUtc = nowUtc.AddSeconds(holdSeconds);
    }

    // A ticket was sold from the panel: the customer still has to walk to the PC and log in.
    public void RestartGuard(DateTime nowUtc, int holdSeconds)
    {
        Need(Status == QueueStatus.Arrived, "Orang ini belum datang.");
        HoldUntilUtc = nowUtc.AddSeconds(holdSeconds);
    }

    // "+5 menit": once per call.
    public void Extend(int holdSeconds)
    {
        Need(Status == QueueStatus.Called, "Orang ini tidak sedang dipanggil.");
        Need(!Extended, "Waktu tahan sudah ditambah sekali.");
        HoldUntilUtc = HoldUntilUtc!.Value.AddSeconds(holdSeconds);
        Extended = true;
    }

    // The timer waits (payment dialog for this PC is open).
    public void PauseHold(TimeSpan elapsed)
    {
        if (HoldsPc && elapsed > TimeSpan.Zero) HoldUntilUtc += elapsed;
    }

    // The app was closed and the hold ran out meanwhile: a fresh hold instead of "Terlewat".
    public bool FreshHoldAfterRestart(DateTime nowUtc, int holdSeconds)
    {
        if (!HoldsPc || HoldUntilUtc > nowUtc) return false;
        HoldUntilUtc = nowUtc.AddSeconds(holdSeconds);
        return true;
    }

    // "Lewati" or the time ran out.
    public void Miss(DateTime nowUtc, string note)
    {
        Need(HoldsPc, "Orang ini tidak sedang menahan PC.");
        Status = QueueStatus.Missed;
        HoldUntilUtc = null;
        End(nowUtc, note);
    }

    // "Lepas PC ini", or the PC went offline / broken: waiting again, at the front of the line.
    public void BackToFront(long order)
    {
        Need(HoldsPc, "Orang ini tidak sedang menahan PC.");
        Status = QueueStatus.Waiting;
        PcId = null;
        HoldUntilUtc = null;
        Extended = false;
        Order = order;
    }

    // A session started on the held PC.
    public void Finish(DateTime nowUtc)
    {
        Need(Status == QueueStatus.Arrived, "Orang ini belum datang.");
        Status = QueueStatus.Done;
        HoldUntilUtc = null;
        End(nowUtc, null);
    }

    // "Masukkan lagi": back in line at the very end.
    public void Requeue(DateTime nowUtc, long order)
    {
        Need(Status == QueueStatus.Missed, "Hanya yang Terlewat bisa dimasukkan lagi.");
        Status = QueueStatus.Waiting;
        PcId = null;
        Extended = false;
        Order = order;
        QueuedAtUtc = nowUtc;
        EndedAtUtc = null;
        EndNote = null;
    }

    // "Hapus" (only while waiting) or end of the business day (any active entry). The row stays as history.
    public void Remove(DateTime nowUtc, string note, bool endOfDay = false)
    {
        Need(endOfDay ? IsActive : Status == QueueStatus.Waiting, "Hanya yang menunggu bisa dihapus.");
        Status = QueueStatus.Removed;
        HoldUntilUtc = null;
        End(nowUtc, note);
    }

    private void End(DateTime nowUtc, string? note)
    {
        EndedAtUtc = nowUtc;
        EndNote = note;
    }

    private static void Need(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }
}

public static class QueueRules
{
    public const int NameMin = 2, NameMax = 20, PhoneMin = 9, PhoneMax = 14;
    public const int DefaultHoldSeconds = 5 * 60;
    public static readonly int[] HoldSecondsOptions = [3 * 60, 5 * 60, 10 * 60, 15 * 60];
#if DEBUG
    public const int DevHoldSeconds = 10;   // DEV ONLY (Debug build): test the countdown quickly
#endif

    public static bool HoldSecondsAllowed(int seconds) =>
        HoldSecondsOptions.Contains(seconds)
#if DEBUG
        || seconds == DevHoldSeconds
#endif
        ;

    // "  rizal   2 " -> "rizal 2"
    public static string NormalizeName(string? name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // "0812-0000 1111" -> "081200001111"; empty -> null. Anything else is kept as typed (NameError / PhoneError say no).
    public static string? NormalizePhone(string? phone)
    {
        var p = (phone ?? "").Replace(" ", "").Replace("-", "");
        return p.Length == 0 ? null : p;
    }

    public static string? NameError(string? name)
    {
        var n = NormalizeName(name);
        if (n.Length < NameMin) return "Isi nama (min. 2 huruf).";
        if (n.Length > NameMax) return "Nama maksimal 20 huruf.";
        return null;
    }

    public static string? PhoneError(string? phone)
    {
        var p = NormalizePhone(phone);
        if (p is null) return null;
        if (!p.All(char.IsAsciiDigit)) return "No HP hanya angka. Boleh dikosongkan.";
        if (p.Length < PhoneMin) return "No HP terlalu pendek. Boleh dikosongkan.";
        if (p.Length > PhoneMax) return "No HP terlalu panjang (maksimal 14 angka).";
        return null;
    }

    public static string DuplicateText(string name, string className) =>
        $"\"{name}\" sudah ada di antrean {className}. Tambahkan pembeda, contoh: {name} 2.";

    public static bool SameName(string a, string b) =>
        string.Equals(NormalizeName(a), NormalizeName(b), StringComparison.OrdinalIgnoreCase);

    // "081200001111" -> "0812-0000-1111"
    public static string FormatPhone(string phone) =>
        phone.Length <= 8 ? phone : $"{phone[..4]}-{phone[4..8]}-{phone[8..]}";

    // The queue is cleared after the business day closes: same end of day as the 1-hour package (23:59:59 WIB).
    public static bool DayIsOver(DateTime createdUtc, DateTime nowUtc) => nowUtc > PackageValidity.EndOfDayUtc(createdUtc);

    // 00:00:00 WIB of today, as UTC ("Selesai hari ini", "Terlewat" of today).
    public static DateTime DayStartUtc(DateTime nowUtc) => PackageValidity.EndOfDayUtc(nowUtc).AddSeconds(1).AddDays(-1);

    public static string HoldText(int seconds) => seconds % 60 == 0 ? $"{seconds / 60} menit" : $"{seconds} detik";

    // TV strip: "Paket 100 Jam Regular Rp600.000 · Hemat Rp200.000 · Khusus member" (Hemat = 100 x 1-hour price - package).
    public static string PromoText(string className, long price100, long price1h)
    {
        var save = price1h * 100 - price100;
        return $"Paket 100 Jam {className} {Fmt.Rp(price100)}" + (save > 0 ? $" · Hemat {Fmt.Rp(save)}" : "") + " · Khusus member";
    }
}
