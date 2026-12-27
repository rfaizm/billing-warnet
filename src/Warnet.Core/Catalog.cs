namespace Warnet.Core;

// PC class: Regular, Premium, VIP. Each class has its own packages.
public sealed class PcClass
{
    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public SeatClass Kind { get; private set; }

    private PcClass() { } // for EF Core
}

// One customer PC, e.g. PC 07 (Regular).
public sealed class Pc
{
    public int Id { get; private set; }
    public int Number { get; private set; }
    public int PcClassId { get; private set; }
    public bool NeedsCheck { get; private set; }        // "Perlu dicek": login refused until the operator taps "Tandai OK"
    public string? NeedsCheckNote { get; private set; }
    public string? MacAddress { get; private set; }     // wired adapter, "AA-BB-CC-DD-EE-FF": reported by the agent, used by "Nyalakan PC"

    public void SetMac(string mac) => MacAddress = mac;

    // Alur 9 "Lepas PC ini": not held for the queue again until it has been used, or "Tahan lagi".
    public bool QueueReleased { get; private set; }
    public void ReleaseFromQueue(bool released) => QueueReleased = released;

    // Alur 10: shown on the lock screen when the PC is back ("Koneksi terputus terlalu lama ... login lagi").
    // Cleared when the next session starts on this PC.
    public string? LockNotice { get; private set; }
    public void SetLockNotice(string? text) => LockNotice = text;

    // ---- Alur 11: pairing ----
    // Registered = the number is in use (shown on the Dashboard). A released number stays as a row (history, reports).
    public bool Registered { get; private set; } = true;
    public string? TokenHash { get; private set; }      // SHA-256 of the PC's secret key (the key itself is never stored)
    public string? MachineName { get; private set; }    // Windows computer name of the paired PC
    public DateTime? PairedAtUtc { get; private set; }

    private Pc() { } // for EF Core

    public static Pc New(int number, int pcClassId) => new() { Number = number, PcClassId = pcClassId, Registered = false };

    // Pair (or replace the computer of) this number. The old key stops working at once.
    public void Pair(string tokenHash, string machineName, int pcClassId, DateTime nowUtc)
    {
        Registered = true;
        TokenHash = tokenHash;
        MachineName = machineName;
        PcClassId = pcClassId;
        PairedAtUtc = nowUtc;
        QueueReleased = false;
        LockNotice = null;
    }

    // "Lepas": the number is free again; the computer goes back to "Belum terdaftar".
    public void Release()
    {
        Registered = false;
        TokenHash = null;
        MachineName = null;
        PairedAtUtc = null;
        NeedsCheck = false;
        NeedsCheckNote = null;
    }

    public void ChangeClass(int pcClassId) => PcClassId = pcClassId;

    public void MarkNeedsCheck(string? note)
    {
        NeedsCheck = true;
        NeedsCheckNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    public void MarkOk()
    {
        NeedsCheck = false;
        NeedsCheckNote = null;
    }
}

// One package for sale, e.g. "Regular 5 Jam = Rp35.000". Price can be edited later in Settings.
public sealed class Package
{
    public int Id { get; private set; }
    public int PcClassId { get; private set; }
    public int Hours { get; private set; }
    public long Price { get; private set; }
    public bool MemberOnly { get; private set; }   // 100h: members only
    public bool Active { get; private set; } = true;   // "Dijual" (Alur 11): not sold = hidden everywhere

    private Package() { } // for EF Core

    public void SetPrice(long price) => Price = price;
    public void SetSold(bool sold) => Active = sold;
}
