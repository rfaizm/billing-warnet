namespace Warnet.Core;

public enum GuestTicketMode
{
    /// <summary>Normal: printed code + PIN. Guest can log out and back in until end of day.</summary>
    PrintedTicket,

    /// <summary>Printer broken: operator starts the PC directly. Leftover hours are lost at session end.</summary>
    OperatorStarted,
}

/// <summary>
/// Hours bought by a walk-in guest (PRD section 8.2). The balance is stored in whole minutes.
/// </summary>
public sealed class GuestTicket
{
    // The warnet is in Jakarta (UTC+7). "End of day" means end of day in Jakarta.
    private static readonly TimeZoneInfo Jakarta = TimeZoneInfo.FindSystemTimeZoneById("Asia/Jakarta");

    public GuestTicketMode Mode { get; }
    public long MinutesBalance { get; private set; }

    /// <summary>End of the business day the ticket was bought in (UTC). Never changes.</summary>
    public DateTimeOffset ValidUntil { get; }

    private GuestTicket(GuestTicketMode mode, long minutes, DateTimeOffset validUntil)
    {
        Mode = mode;
        MinutesBalance = minutes;
        ValidUntil = validUntil;
    }

    /// <summary>
    /// Sells a guest ticket. <paramref name="businessDayEnd"/> is the closing time in Jakarta,
    /// e.g. 00:00 (midnight) or 02:00 if the warnet stays open after midnight.
    /// </summary>
    public static GuestTicket Create(GuestTicketMode mode, long minutes, TimeProvider clock, TimeOnly businessDayEnd)
    {
        if (minutes <= 0)
            throw new ArgumentOutOfRangeException(nameof(minutes), "A ticket needs more than 0 minutes.");

        return new GuestTicket(mode, minutes, NextBusinessDayEnd(clock.GetUtcNow(), businessDayEnd));
    }

    /// <summary>
    /// The first closing time AFTER <paramref name="nowUtc"/>.
    /// Closing 00:00, bought 15:00 -> tonight 00:00. Closing 02:00, bought 01:00 -> 02:00 the same night.
    /// </summary>
    public static DateTimeOffset NextBusinessDayEnd(DateTimeOffset nowUtc, TimeOnly businessDayEnd)
    {
        var nowJakarta = TimeZoneInfo.ConvertTime(nowUtc, Jakarta);
        var closingJakarta = new DateTimeOffset(
            DateOnly.FromDateTime(nowJakarta.DateTime).ToDateTime(businessDayEnd),
            nowJakarta.Offset);

        if (closingJakarta <= nowJakarta)
            closingJakarta = closingJakarta.AddDays(1);

        return closingJakarta.ToUniversalTime();
    }

    /// <summary>Guest buys more time from the PC (FR-G3, FR-G4). ValidUntil does NOT move.</summary>
    public void Extend(long minutes, TimeProvider clock)
    {
        if (minutes <= 0)
            throw new ArgumentOutOfRangeException(nameof(minutes), "Cannot extend by 0 or fewer minutes.");
        if (IsExpired(clock))
            throw new InvalidOperationException("Ticket is expired.");

        MinutesBalance += minutes;
    }

    /// <summary>Takes used FULL minutes from the balance (FR-M8, no rounding up).</summary>
    public void Deduct(long minutes, TimeProvider clock)
    {
        if (minutes < 0)
            throw new ArgumentOutOfRangeException(nameof(minutes), "Cannot deduct a negative amount.");
        if (IsExpired(clock))
            throw new InvalidOperationException("Ticket is expired.");
        if (minutes > MinutesBalance)
            throw new InvalidOperationException("Not enough minutes on the ticket.");

        MinutesBalance -= minutes;
    }

    public bool IsExpired(TimeProvider clock) => clock.GetUtcNow() >= ValidUntil;

    /// <summary>
    /// If past ValidUntil: sets balance to 0 and returns the lost minutes for the
    /// expiry event (FR-G5). Otherwise returns 0.
    /// </summary>
    public long Expire(TimeProvider clock)
    {
        if (!IsExpired(clock))
            return 0;

        return TakeAll();
    }

    /// <summary>
    /// The guest's session ended (logout, or operator stopped it).
    /// Printed ticket: hours are kept, returns 0.
    /// Operator-started: hours are lost, returns the lost minutes for the expiry event.
    /// </summary>
    public long EndSession()
    {
        if (Mode == GuestTicketMode.PrintedTicket)
            return 0;

        return TakeAll();
    }

    private long TakeAll()
    {
        var lost = MinutesBalance;
        MinutesBalance = 0;
        return lost;
    }
}
