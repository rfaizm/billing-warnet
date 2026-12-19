using Warnet.Core;

namespace Warnet.Core.Tests;

public class WarningAndOrderTests
{
    private static readonly DateTime T0 = new(2026, 12, 21, 3, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Warnings_fire_once_at_10_5_1_minutes()
    {
        var s = PcSession.StartByOperator(1, T0);
        var fired = new List<int>();
        for (long sec = 700; sec >= 0; sec--)
            if (s.TakeWarning(sec) is { } m) fired.Add(m);

        Assert.Equal([10, 5, 1], fired);
    }

    [Fact]
    public void Buying_more_time_resets_warnings()
    {
        var s = PcSession.StartByOperator(1, T0);
        Assert.Equal(10, s.TakeWarning(600));
        Assert.Null(s.TakeWarning(1200));   // topped up above 10 minutes
        Assert.Equal(10, s.TakeWarning(590));
    }

    [Fact]
    public void Order_code_is_4_digits_and_skips_codes_in_use()
    {
        var numbers = new Queue<int>([4821, 77]);
        Assert.Equal("0077", TicketCodes.NewOrderCode(c => c == "4821", () => numbers.Dequeue()));
        Assert.Matches("^[0-9]{4}$", TicketCodes.NewOrderCode(_ => false));
    }

    [Fact]
    public void Order_expires_15_minutes_after_creation()
    {
        var o = new PendingOrder("4821", 3, 1, 1, 2, 16_000, T0);
        Assert.True(o.IsOpen(T0.AddMinutes(14).AddSeconds(59)));
        Assert.False(o.IsOpen(T0.AddMinutes(15)));
    }

    [Fact]
    public void Order_can_only_be_handled_once()
    {
        var o = new PendingOrder("4821", 3, 1, 1, 2, 16_000, T0);
        o.Accept(operatorId: 1, paymentId: 9);
        Assert.Throws<InvalidOperationException>(() => o.Reject(1, "salah"));
    }
}
