using Microsoft.Extensions.Time.Testing;
using Warnet.Core;

namespace Warnet.Core.Tests;

public class PcPresenceTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Pc_never_heard_from_is_offline()
    {
        Assert.False(new PcPresence(_clock).IsOnline(1));
    }

    [Fact]
    public void Pc_is_online_right_after_heartbeat()
    {
        var presence = new PcPresence(_clock);

        presence.MarkSeen(1);

        Assert.True(presence.IsOnline(1));
        Assert.False(presence.IsOnline(2));
    }

    [Fact]
    public void Pc_stays_online_until_just_before_15_seconds()
    {
        var presence = new PcPresence(_clock);
        presence.MarkSeen(1);

        _clock.Advance(TimeSpan.FromSeconds(14.9));

        Assert.True(presence.IsOnline(1));
    }

    [Fact]
    public void Pc_is_offline_after_15_seconds_without_heartbeat()
    {
        var presence = new PcPresence(_clock);
        presence.MarkSeen(1);

        _clock.Advance(TimeSpan.FromSeconds(15));

        Assert.False(presence.IsOnline(1));
    }

    [Fact]
    public void New_heartbeat_brings_pc_back_online()
    {
        var presence = new PcPresence(_clock);
        presence.MarkSeen(1);
        _clock.Advance(TimeSpan.FromSeconds(20));

        presence.MarkSeen(1);

        Assert.True(presence.IsOnline(1));
    }
}
