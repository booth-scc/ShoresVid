using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: Handoff as two independent sessions (Live and Next, at most two), and shutdown: Follow
/// loops stop first, then the safety supervisor's Quit stop stops every Camera in one 2 s budget.
/// </summary>
public class FollowRuntimeHandoffAndShutdownTests
{
    [Fact]
    public async Task Two_cameras_follow_at_once_and_stopping_one_leaves_the_other_running()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        // Starting Follow on Cam-1 (Live) does not disturb Cam-3 on Next.
        var liveStart = await fixture.StartOnLiveAsync(FollowRuntimeFixture.Cam1);
        Assert.IsType<CommandOutcome.Applied>(liveStart);

        Assert.Equal(
            new[] { FollowRuntimeFixture.Cam1, FollowRuntimeFixture.Cam3 }.OrderBy(id => id),
            fixture.Runtime.FollowingCameras.OrderBy(id => id));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam1).State);
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Equal(
            new[] { FollowRuntimeFixture.Cam1, FollowRuntimeFixture.Cam3 }.OrderBy(id => id),
            fixture.Perception.Started.OrderBy(id => id));
        Assert.NotSame(
            fixture.Perception.StartedTaps[FollowRuntimeFixture.Cam1],
            fixture.Perception.StartedTaps[FollowRuntimeFixture.Cam3]);

        // Both sessions steer independently; Live steering needs no further confirmation.
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam1,
            [fixture.Observe(520, TrackerTestScene.Red)]);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Blue)]);
        for (var i = 0; i < 2; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam1);
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
        }

        Assert.NotEmpty(fixture.Cam1Transport.Steers);
        Assert.NotEmpty(fixture.Cam3Transport.Steers);
        Assert.Equal(0, fixture.Cam1Transport.StopCalls);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);

        var stop3 = await fixture.Runtime.StopAsync(FollowRuntimeFixture.Cam3);
        var appliedStop = Assert.IsType<CommandOutcome.Applied>(stop3);
        Assert.Equal(SafetyStopCause.VolunteerStop, appliedStop.Cause);
        Assert.Equal(SafetyStopDelivery.Delivered, appliedStop.Delivery);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.Equal(0, fixture.Cam1Transport.StopCalls);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        Assert.DoesNotContain(FollowRuntimeFixture.Cam1, fixture.Perception.Stopped);
        Assert.Equal(new[] { FollowRuntimeFixture.Cam1 }, fixture.Runtime.FollowingCameras);
        Assert.Equal(FollowState.Stopped, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Equal(SafetyStopCause.VolunteerStop, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).StopCause);
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam1).State);

        var cam3Steers = fixture.Cam3Transport.Steers.Count;
        var cam1Steers = fixture.Cam1Transport.Steers.Count;
        for (var i = 0; i < 2; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam1);
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
        }

        Assert.True(fixture.Cam1Transport.Steers.Count > cam1Steers);
        Assert.Equal(cam3Steers, fixture.Cam3Transport.Steers.Count);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam1));
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
    }

    [Fact]
    public async Task A_third_camera_is_refused_while_two_are_already_following()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        Assert.IsType<CommandOutcome.Applied>(await fixture.StartOnLiveAsync(FollowRuntimeFixture.Cam1));

        // Both Live inputs and Next name cameras; Cam-4 is also on the incoming Live bus. The
        // guard alone would ask for confirmation, so the runtime enforces the cap of two.
        fixture.Switcher.Current = new SwitcherSnapshot(
            SwitcherConnection.Connected,
            SwitcherPhase.InTransition,
            Live: 1,
            Next: 3,
            LiveInputs: [1, 3, 4],
            LastKnown: null,
            UpdatedAt: new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero),
            Age: TimeSpan.Zero);
        Assert.Equal(2, fixture.Service.FollowingCameras.Count);
        Assert.Equal(2, fixture.Runtime.FollowingCameras.Count);

        fixture.PublishFresh(FollowRuntimeFixture.Cam4);
        var outcome = await fixture.Runtime.StartAsync(FollowRuntimeFixture.Cam4);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("two", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(FollowRuntimeFixture.Cam4, fixture.Perception.Started);
        Assert.DoesNotContain(FollowRuntimeFixture.Cam4, fixture.Runtime.FollowingCameras);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam4));
        Assert.Equal(FollowState.Unavailable, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam4).State);
        Assert.Empty(fixture.Cam4Transport.Steers);
        Assert.Equal(0, fixture.Cam4Transport.StopCalls);
    }

    [Fact]
    public async Task Quit_stops_all_Follow_loops_first_then_safety_stops_every_camera_within_the_budget()
    {
        var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        var supervisor = fixture.AttachSupervisor();
        try
        {
            await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
            Assert.IsType<CommandOutcome.Applied>(await fixture.StartOnLiveAsync(FollowRuntimeFixture.Cam1));
            fixture.Perception.SetObservations(
                FollowRuntimeFixture.Cam1,
                [fixture.Observe(520, TrackerTestScene.Red)]);
            fixture.Perception.SetObservations(
                FollowRuntimeFixture.Cam3,
                [fixture.Observe(520, TrackerTestScene.Blue)]);
            fixture.PublishFresh(FollowRuntimeFixture.Cam1);
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
            Assert.NotEmpty(fixture.Cam1Transport.Steers);
            Assert.NotEmpty(fixture.Cam3Transport.Steers);

            // Both stops ignore cancellation, so only the single 2 s budget can finish shutdown.
            fixture.Cam1Transport.StopWaitsFor = new TaskCompletionSource<CameraMoveResult>().Task;
            fixture.Cam3Transport.StopWaitsFor = new TaskCompletionSource<CameraMoveResult>().Task;
            fixture.Cam1Transport.QueuedMoves = 1;
            fixture.Cam3Transport.QueuedMoves = 2;

            var runtimeDispose = fixture.Runtime.DisposeAsync();
            Assert.True(runtimeDispose.IsCompletedSuccessfully);
            await runtimeDispose;

            // Runtime disposal stopped the loops and perception workers but sent no stops of its own.
            Assert.Equal(0, fixture.Cam1Transport.StopCalls);
            Assert.Equal(0, fixture.Cam3Transport.StopCalls);
            Assert.Empty(fixture.Runtime.FollowingCameras);
            Assert.Contains(FollowRuntimeFixture.Cam1, fixture.Perception.Stopped);
            Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
            Assert.Equal(2, fixture.Service.FollowingCameras.Count);
            Assert.Equal(0, fixture.Log.Entries.Count(item => item.EventName == "safety.stop"));

            var cam1Steers = fixture.Cam1Transport.Steers.Count;
            var cam3Steers = fixture.Cam3Transport.Steers.Count;
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(cam1Steers, fixture.Cam1Transport.Steers.Count);
            Assert.Equal(cam3Steers, fixture.Cam3Transport.Steers.Count);

            var safetyDispose = supervisor.DisposeAsync().AsTask();
            Assert.False(safetyDispose.IsCompleted);
            Assert.Equal(1, fixture.Cam1Transport.StopCalls);
            Assert.Equal(1, fixture.Cam3Transport.StopCalls);
            Assert.Equal(0, fixture.Cam1Transport.QueuedMoves);
            Assert.Equal(0, fixture.Cam3Transport.QueuedMoves);
            Assert.Empty(fixture.Service.FollowingCameras);

            fixture.Clock.Advance(TimeSpan.FromMilliseconds(1999));
            Assert.False(safetyDispose.IsCompleted);
            fixture.Clock.Advance(TimeSpan.FromMilliseconds(1));
            await safetyDispose;

            // The safety Quit stop stops every Camera once; the two wedged ones time out at the
            // single budget, the idle third Camera reports Delivered.
            var safetyStops = fixture.Log.Entries.Where(item => item.EventName == "safety.stop").ToList();
            Assert.Equal(3, safetyStops.Count);
            Assert.All(safetyStops, entry =>
                Assert.Equal(nameof(SafetyStopCause.Quit), entry.Fields!["cause"]));
            Assert.Equal(2, safetyStops.Count(entry =>
                entry.Fields!["outcome"] as string == nameof(SafetyStopDelivery.Undelivered)));
            Assert.Single(safetyStops, entry =>
                entry.Fields!["camera"] as string == FollowRuntimeFixture.Cam4 &&
                entry.Fields["outcome"] as string == nameof(SafetyStopDelivery.Delivered));
            Assert.Equal(1, fixture.Cam1Transport.StopCalls);
            Assert.Equal(1, fixture.Cam3Transport.StopCalls);
            Assert.Equal(1, fixture.Cam4Transport.StopCalls);

            // The runtime's Follow stop evidence precedes the safety Quit stops.
            var runtimeStopped = fixture.Log.Entries
                .Select((entry, index) => (entry, index))
                .Where(item => item.entry.EventName == "follow.stopped")
                .ToList();
            Assert.Equal(2, runtimeStopped.Count);
            Assert.All(runtimeStopped, item =>
            {
                Assert.Equal(nameof(SafetyStopCause.Quit), item.entry.Fields!["cause"]);
                Assert.True(item.index < fixture.Log.Entries
                    .Select((entry, index) => (entry, index))
                    .First(safety => safety.entry.EventName == "safety.stop").index);
            });
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }
}
