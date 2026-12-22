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
