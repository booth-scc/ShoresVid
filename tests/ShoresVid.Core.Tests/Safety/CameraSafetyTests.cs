using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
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

    [Fact]
    public async Task A_Next_change_stops_the_old_Next_with_cause_NextChanged()
    {
        await using var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);
        fixture.Guard.Switcher.Stable(live: 1, next: 2);

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyFixture.Cam3, stop.CameraId);
        Assert.Equal(SafetyStopCause.NextChanged, stop.Cause);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
        Assert.Equal(0, fixture.Guard.Cam1Transport.StopCalls);

        fixture.Guard.Switcher.Stable(live: 1, next: 3);
        fixture.Guard.Switcher.Stable(live: 1, next: 2);

        Assert.Single(stops);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task A_cut_onto_a_held_camera_stops_it_with_cause_WentLive()
    {
        await using var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);
        fixture.Guard.Switcher.InTransition(live: 1, next: 3);

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyFixture.Cam3, stop.CameraId);
        Assert.Equal(SafetyStopCause.WentLive, stop.Cause);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);

        fixture.Guard.Switcher.Stable(live: 3, next: 1);

        Assert.Single(stops);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task A_running_Follow_is_not_stopped_when_its_camera_goes_Live()
    {
        await using var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        Assert.IsType<CommandOutcome.Applied>(
            await fixture.Guard.Service.StartFollowAsync(SafetyFixture.Cam3));

        // A manual zoom keeps Follow running (the guard's interlock), so a held move can coexist
        // with Follow. The safety model still exempts the Follow from the WentLive stop.
        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);
        fixture.Guard.Switcher.InTransition(live: 1, next: 3);

        Assert.Empty(stops);
        Assert.Equal(0, fixture.Guard.Cam3Transport.StopCalls);
        Assert.IsType<CommandOutcome.Applied>(
            await fixture.Guard.Service.SteerFollowAsync(SafetyFixture.Cam3, 10, 0));
    }

    [Fact]
    public async Task Quit_stops_every_camera_within_the_budget_and_drops_the_queue()
    {
        var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Guard.Cam1Transport.QueuedMoves = 1;
        fixture.Guard.Cam3Transport.QueuedMoves = 2;

        var never = new TaskCompletionSource<CameraMoveResult>();
        fixture.Guard.Cam3Transport.StopWaitsFor = never.Task;

        var dispose = fixture.Supervisor.DisposeAsync().AsTask();

        Assert.False(dispose.IsCompleted);
        Assert.Equal(0, fixture.Guard.Cam1Transport.QueuedMoves);
        Assert.Equal(0, fixture.Guard.Cam3Transport.QueuedMoves);

        fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.False(dispose.IsCompleted);

        fixture.Guard.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await dispose;

        Assert.Equal(2, stops.Count);

        var cam1 = Assert.Single(stops, stop => stop.CameraId == SafetyFixture.Cam1);
        Assert.Equal(SafetyStopCause.Quit, cam1.Cause);
        Assert.Equal(SafetyStopDelivery.Delivered, cam1.Delivery);

        var cam3 = Assert.Single(stops, stop => stop.CameraId == SafetyFixture.Cam3);
        Assert.Equal(SafetyStopCause.Quit, cam3.Cause);
        Assert.Equal(SafetyStopDelivery.Undelivered, cam3.Delivery);

        Assert.Equal(1, fixture.Guard.Cam1Transport.StopCalls);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task An_offline_transport_is_reported_and_stops_once_with_cause_Offline()
    {
        await using var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Guard.Cam3Transport.StopResult =
            new CameraMoveResult(CameraMoveOutcome.Offline, "the camera is offline");
        fixture.Guard.Cam3Transport.SetState(CameraConnectionState.Offline);

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyFixture.Cam3, stop.CameraId);
        Assert.Equal(SafetyStopCause.Offline, stop.Cause);
        Assert.Equal(SafetyStopDelivery.Undelivered, stop.Delivery);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
        Assert.True(fixture.Guard.Log.Contains("safety.offline"));

        fixture.Guard.Cam3Transport.SetState(CameraConnectionState.Online);
        fixture.Guard.Clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Empty(fixture.Guard.Cam3Transport.Moves);
        Assert.Empty(fixture.Guard.Cam3Transport.Zooms);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task A_stop_that_cannot_be_delivered_is_reported_and_never_retried()
    {
        await using var fixture = new SafetyFixture(live: 1, next: 3);
        var stops = new List<SafetyStopOutcome>();
        fixture.Supervisor.Stopped += (_, outcome) => stops.Add(outcome);

        fixture.Guard.Cam3Transport.StopResult =
            new CameraMoveResult(CameraMoveOutcome.TimedOut, "the stop was not acknowledged");

        fixture.Supervisor.BeginHold(SafetyFixture.Cam3);
        await fixture.Supervisor.ReleaseAsync(SafetyFixture.Cam3);

        var stop = Assert.Single(stops);
        Assert.Equal(SafetyStopDelivery.Undelivered, stop.Delivery);
        Assert.Contains("did not confirm", stop.Detail);
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);

        fixture.Guard.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, fixture.Guard.Cam3Transport.StopCalls);
    }
}
