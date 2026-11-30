namespace Carbot.Tests;

public class DisconnectTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly DisconnectTracker _tracker = new(TimeSpan.FromMinutes(5));

    [Fact]
    public void Connected_never_triggers_a_restart()
    {
        for (var m = 0; m <= 60; m++)
        {
            Assert.False(_tracker.Observe(connected: true, T0.AddMinutes(m)));
        }
    }

    [Fact]
    public void Short_disconnect_does_not_trigger_a_restart()
    {
        Assert.False(_tracker.Observe(false, T0));
        Assert.False(_tracker.Observe(false, T0.AddMinutes(4.5)));
    }

    [Fact]
    public void Disconnect_longer_than_limit_triggers_a_restart()
    {
        _tracker.Observe(false, T0);

        Assert.True(_tracker.Observe(false, T0.AddMinutes(5)));
    }

    [Fact]
    public void Reconnecting_resets_the_timer()
    {
        _tracker.Observe(false, T0);
        _tracker.Observe(false, T0.AddMinutes(4));
        _tracker.Observe(true, T0.AddMinutes(4.5)); // Discord.Net reconnected by itself

        // A new outage starts counting from scratch
        Assert.False(_tracker.Observe(false, T0.AddMinutes(6)));
        Assert.False(_tracker.Observe(false, T0.AddMinutes(10)));
        Assert.True(_tracker.Observe(false, T0.AddMinutes(11)));
    }
}
