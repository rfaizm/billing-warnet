using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class GuestTicketTests
{
    private static readonly TimeOnly Midnight = new(0, 0);
    private static readonly TimeOnly TwoAm = new(2, 0);

    // Jakarta is UTC+7. Helper so tests can talk in Jakarta time.
    private static DateTimeOffset Jakarta(int day, int hour, int minute = 0) =>
        new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static FakeTimeProvider ClockAt(DateTimeOffset time) => new(time);

    // ---- Valid until end of business day ----

    [Fact]
    public void Ticket_bought_in_afternoon_is_valid_until_midnight()
    {
        var clock = ClockAt(Jakarta(1, 15));

        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 120, clock, Midnight);

        Assert.Equal(Jakarta(2, 0), ticket.ValidUntil);
    }

    [Fact]
    public void Closing_after_midnight_ticket_bought_before_midnight_lasts_until_2am_next_day()
    {
        var clock = ClockAt(Jakarta(1, 23));

        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, TwoAm);

        Assert.Equal(Jakarta(2, 2), ticket.ValidUntil);
    }

    [Fact]
    public void Closing_after_midnight_ticket_bought_at_1am_lasts_until_2am_same_night()
    {
        var clock = ClockAt(Jakarta(2, 1));

        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, TwoAm);

        Assert.Equal(Jakarta(2, 2), ticket.ValidUntil);
    }

    [Fact]
    public void ValidUntil_is_stored_in_utc()
    {
        var clock = ClockAt(Jakarta(1, 15));

        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);

        Assert.Equal(TimeSpan.Zero, ticket.ValidUntil.Offset);
    }

    [Fact]
    public void Ticket_with_zero_minutes_fails()
    {
        var clock = ClockAt(Jakarta(1, 15));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => GuestTicket.Create(GuestTicketMode.PrintedTicket, 0, clock, Midnight));
    }

    [Fact]
    public void Ticket_is_not_expired_one_second_before_closing()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);

        clock.SetUtcNow(Jakarta(2, 0).AddSeconds(-1));

        Assert.False(ticket.IsExpired(clock));
    }

    [Fact]
    public void Ticket_expires_at_closing_time()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);

        clock.SetUtcNow(Jakarta(2, 0));

        Assert.True(ticket.IsExpired(clock));
    }

    [Fact]
    public void Expire_sets_balance_to_zero_and_returns_lost_minutes()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 120, clock, Midnight);
        ticket.Deduct(30, clock);
        clock.SetUtcNow(Jakarta(2, 0));

        var lost = ticket.Expire(clock);

        Assert.Equal(90, lost);
        Assert.Equal(0, ticket.MinutesBalance);
    }

    [Fact]
    public void Expire_before_closing_does_nothing()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 120, clock, Midnight);

        Assert.Equal(0, ticket.Expire(clock));
        Assert.Equal(120, ticket.MinutesBalance);
    }

    // ---- Extend: adds minutes, validity stays the same ----

    [Fact]
    public void Extend_adds_minutes_but_does_not_move_ValidUntil()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);
        clock.SetUtcNow(Jakarta(1, 20));

        ticket.Extend(120, clock);

        Assert.Equal(180, ticket.MinutesBalance);
        Assert.Equal(Jakarta(2, 0), ticket.ValidUntil);
    }

    [Fact]
    public void Operator_started_ticket_can_be_extended()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.OperatorStarted, 60, clock, Midnight);

        ticket.Extend(60, clock);

        Assert.Equal(120, ticket.MinutesBalance);
    }

    [Fact]
    public void Extend_expired_ticket_fails()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);
        clock.SetUtcNow(Jakarta(2, 0));

        Assert.Throws<InvalidOperationException>(() => ticket.Extend(60, clock));
    }

    // ---- Deduct ----

    [Fact]
    public void Deduct_one_minute_removes_exactly_one_minute()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);

        ticket.Deduct(1, clock);

        Assert.Equal(59, ticket.MinutesBalance);
    }

    [Fact]
    public void Deduct_more_than_balance_fails()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);

        Assert.Throws<InvalidOperationException>(() => ticket.Deduct(61, clock));
    }

    [Fact]
    public void Deduct_on_expired_ticket_fails()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 60, clock, Midnight);
        clock.SetUtcNow(Jakarta(2, 0));

        Assert.Throws<InvalidOperationException>(() => ticket.Deduct(1, clock));
    }

    // ---- End of session: printed keeps hours, operator-started loses them ----

    [Fact]
    public void Printed_ticket_keeps_remaining_minutes_after_session_ends()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.PrintedTicket, 120, clock, Midnight);
        ticket.Deduct(30, clock);

        var lost = ticket.EndSession();

        Assert.Equal(0, lost);
        Assert.Equal(90, ticket.MinutesBalance);
    }

    [Fact]
    public void Operator_started_ticket_loses_remaining_minutes_after_session_ends()
    {
        var clock = ClockAt(Jakarta(1, 15));
        var ticket = GuestTicket.Create(GuestTicketMode.OperatorStarted, 120, clock, Midnight);
        ticket.Deduct(30, clock);

        var lost = ticket.EndSession();

        Assert.Equal(90, lost);
        Assert.Equal(0, ticket.MinutesBalance);
    }
}
