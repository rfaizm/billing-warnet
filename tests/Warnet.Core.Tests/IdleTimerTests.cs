using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class IdleTimerTests
{
    [Fact]
    public void Idle_after_10_minutes_not_at_9_59()
    {
        var time = new FakeTimeProvider();
        var idle = new IdleTimer(time, TimeSpan.FromMinutes(10));

        time.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.False(idle.IsIdle);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(idle.IsIdle);
    }

    [Fact]
    public void Activity_resets_timer()
    {
        var time = new FakeTimeProvider();
        var idle = new IdleTimer(time, TimeSpan.FromMinutes(10));

        time.Advance(TimeSpan.FromMinutes(8));
        idle.Reset();
        time.Advance(TimeSpan.FromMinutes(8));
        Assert.False(idle.IsIdle);
    }
}
