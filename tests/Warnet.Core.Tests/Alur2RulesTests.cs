using Warnet.Core;

namespace Warnet.Core.Tests;

public class ValidityTests
{
    // Jakarta = UTC+7. 10:00 WIB = 03:00 UTC.
    private static readonly DateTime Monday10Wib = new(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(5, 24)]
    [InlineData(10, 48)]
    [InlineData(100, 720)]
    public void Packages_add_fixed_hours(int package, int hours)
    {
        Assert.Equal(Monday10Wib.AddHours(hours), PackageValidity.ExpiresAtUtc(package, Monday10Wib));
    }

    [Fact]
    public void One_hour_ends_at_2359_same_day_even_at_2330()
    {
        var at2330Wib = new DateTime(2026, 12, 21, 16, 30, 0, DateTimeKind.Utc); // 23:30 WIB
        var expected = new DateTime(2026, 12, 21, 16, 59, 59, DateTimeKind.Utc); // 23:59:59 WIB

        Assert.Equal(expected, PackageValidity.ExpiresAtUtc(1, at2330Wib));
    }

    [Theory]
    [InlineData(11, 48)] // 10h + 1h -> follows 10h
    [InlineData(6, 24)]  // 5h + 1h  -> follows 5h
    public void Chosen_hours_follow_biggest_package(int hours, int validHours)
    {
        Assert.Equal(Monday10Wib.AddHours(validHours), PackageValidity.ForChosenHoursUtc(hours, Monday10Wib));
    }

    [Fact]
    public void Three_hours_follow_one_hour_rule_end_of_day()
    {
        Assert.Equal(PackageValidity.ExpiresAtUtc(1, Monday10Wib), PackageValidity.ForChosenHoursUtc(3, Monday10Wib));
    }
}

public class HintAndTicketTests
{
    [Fact]
    public void Regular_9h_gets_hint_10h_is_cheaper()
    {
        var hint = PackagePricing.CheaperBiggerPackage(PackagePricing.DefaultPricesFor(SeatClass.Regular), 9);
        Assert.Equal((10, 65_000L), hint);
    }

    [Fact]
    public void Vip_6h_gets_no_hint()
    {
        Assert.Null(PackagePricing.CheaperBiggerPackage(PackagePricing.DefaultPricesFor(SeatClass.Vip), 6));
    }

    [Fact]
    public void Describe_split()
    {
        Assert.Equal("5 Jam + 1 Jam", PackagePricing.Describe(6));
        Assert.Equal("10 Jam + 2 × 1 Jam", PackagePricing.Describe(12));
    }

    [Fact]
    public void Ticket_code_skips_codes_in_use()
    {
        var numbers = new Queue<int>([123456, 123456, 654321]);
        var code = TicketCodes.NewCode(c => c == "123456", () => numbers.Dequeue());
        Assert.Equal("654321", code);
    }

    [Fact]
    public void Ticket_code_and_pin_have_right_length()
    {
        Assert.Matches("^[0-9]{6}$", TicketCodes.NewCode(_ => false));
        Assert.Matches("^[0-9]{4}$", TicketCodes.NewPin());
    }

    [Fact]
    public void Cash_change_and_too_little_money()
    {
        Assert.Equal(21_000, Cash.Change(79_000, 100_000));
        Assert.Throws<ArgumentException>(() => Cash.Change(79_000, 50_000));
    }
}

public class SessionClockTests
{
    private static readonly DateTime T0 = new(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);

    private static HourBatch Batch(int hours, DateTime bought) => HourBatch.Bought(1, hours, bought, paymentId: 1);

    [Fact]
    public void One_minute_taken_per_60_seconds_from_soonest_expiring_batch()
    {
        var later = Batch(5, T0);               // expires +24h
        var sooner = Batch(1, T0);              // expires end of day -> used first
        var batches = new List<HourBatch> { later, sooner };
        var s = PcSession.StartByOperator(1, T0);

        s.Tick(batches, T0.AddSeconds(59), false);
        Assert.Equal(60, sooner.MinutesBalance);

        s.Tick(batches, T0.AddSeconds(60), false);
        Assert.Equal(59, sooner.MinutesBalance);
        Assert.Equal(300, later.MinutesBalance);
    }

    [Fact]
    public void Time_up_gives_30_seconds_grace_then_ends()
    {
        var batches = new List<HourBatch> { Batch(1, T0) };
        var s = PcSession.StartByOperator(1, T0);

        s.Tick(batches, T0.AddMinutes(60), false);
        Assert.Equal(SessionState.Grace, s.State);

        s.Tick(batches, T0.AddMinutes(60).AddSeconds(29), false);
        Assert.Equal(SessionState.Grace, s.State);

        s.Tick(batches, T0.AddMinutes(60).AddSeconds(30), false);
        Assert.Equal(SessionState.Ended, s.State);
    }

    [Fact]
    public void Purchase_during_grace_resumes()
    {
        var batches = new List<HourBatch> { Batch(1, T0) };
        var s = PcSession.StartByOperator(1, T0);
        s.Tick(batches, T0.AddMinutes(60), false);

        batches.Add(Batch(1, T0.AddMinutes(60)));
        s.HoursAdded(batches, T0.AddMinutes(60).AddSeconds(10));

        Assert.Equal(SessionState.Active, s.State);
    }

    [Fact]
    public void Grace_waits_while_payment_dialog_is_open()
    {
        var batches = new List<HourBatch> { Batch(1, T0) };
        var s = PcSession.StartByOperator(1, T0);
        var zero = T0.AddMinutes(60);
        s.Tick(batches, zero, false);

        s.Tick(batches, zero.AddSeconds(40), paymentOpen: true);  // 40 s with dialog open
        Assert.Equal(SessionState.Grace, s.State);

        s.Tick(batches, zero.AddSeconds(69), false);  // only 29 s of real grace used
        Assert.Equal(SessionState.Grace, s.State);

        s.Tick(batches, zero.AddSeconds(70), false);
        Assert.Equal(SessionState.Ended, s.State);
    }

    [Fact]
    public void Operator_started_session_loses_leftover_hours_when_ended()
    {
        var batch = Batch(5, T0);
        var s = PcSession.StartByOperator(1, T0);
        s.End([batch], T0.AddMinutes(30));

        Assert.Equal(0, batch.MinutesBalance);
    }
}
