using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Tests.Safety;

public class CameraSafetyTests
{
    [Fact]
    public async Task Releasing_a_held_move_stops_immediately_with_cause_Released()
    {
        await using var fixture = new SafetyFixture();
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);

        await fixture.Supervisor.ReleaseAsync(SafetyFixture.Cam3);

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyFixture.Cam3, stop.CameraId);
        Assert.Equal(SafetyStopCause.Released, stop.Cause);
        Assert.Equal(SafetyStopDelivery.Delivered, stop.Delivery);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
        Assert.Equal(0, fixture.Guard.Cam1Transport.StopCalls);
    }

    [Fact]
    public async Task A_lease_that_stops_renewing_stops_once_with_cause_LeaseLost()
    {
        await using var fixture = new SafetyFixture();
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);

        fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Empty(stops);

        fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(1));

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyStopCause.LeaseLost, stop.Cause);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);

        fixture.Guard.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Single(stops);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task A_lease_renewed_at_10_Hz_never_stops()
    {
        await using var fixture = new SafetyFixture();

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);

        for (var tick = 0; tick < 10; tick++)
        {
            fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(100));
            Assert.True(fixture.Supervisor.Renew(SafetyFixture.Cam3));
        }

        Assert.Equal(0, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task Releasing_before_the_timeout_leaves_exactly_one_stop()
    {
        await using var fixture = new SafetyFixture();

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);
        fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(300));
        await fixture.Supervisor.ReleaseAsync(SafetyFixture.Cam3);

        fixture.Guard.Clock.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }
}
