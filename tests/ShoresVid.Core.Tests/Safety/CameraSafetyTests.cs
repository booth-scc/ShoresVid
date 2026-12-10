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
}
