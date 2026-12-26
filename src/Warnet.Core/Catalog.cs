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

    private Pc() { } // for EF Core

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
    public bool Active { get; private set; } = true;

    private Package() { } // for EF Core
}
