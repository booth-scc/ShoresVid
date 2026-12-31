using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: Follow's identity and failure handling. Lost and stale/missing Picture hold the pose and
/// zoom with an explicit stop; re-acquiring the same identity resumes without a jump; a different
/// person is never adopted; a perception fault, offline Camera or unknown switcher fail closed.
/// </summary>
public class FollowRuntimeIdentityTests
{
    private static async Task<CameraPose> DriveToLostAsync(
        FollowRuntimeFixture fixture,
        string cameraId = FollowRuntimeFixture.Cam3)
    {
        fixture.Perception.SetObservations(
            cameraId,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        for (var i = 0; i < 5; i++)
        {
            fixture.PublishFresh(cameraId);
            fixture.AdvanceTick();
        }

        for (var i = 0; i < 14; i++)
        {
            fixture.PublishFresh(cameraId);
            fixture.Perception.SetObservations(cameraId, []);
            fixture.AdvanceTick();
            if (fixture.Runtime.Snapshot(cameraId).State == FollowState.Lost)
            {
                break;
            }
        }

        Assert.Equal(FollowState.Lost, fixture.Runtime.Snapshot(cameraId).State);
        return fixture.Runtime.Snapshot(cameraId).Pose!;
    }

    [Fact]
    public async Task Lost_holds_pose_and_zoom_with_an_explicit_stop_and_logs_once()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        var lostPose = await DriveToLostAsync(fixture);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Lost, state.State);
        Assert.Contains("not in the Picture", state.Reason!, StringComparison.OrdinalIgnoreCase);
        var lostEntry = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.lost");
        Assert.Equal(FollowRuntimeFixture.Cam3, lostEntry.Fields!["camera"]);
        Assert.Equal("Lost", lostEntry.Fields["state"]);
        Assert.Equal("Holding", lostEntry.Fields["outcome"]);
        Assert.Contains("not in the Picture", (string)lostEntry.Fields["reason"]!, StringComparison.OrdinalIgnoreCase);

        var steersBefore = fixture.Cam3Transport.Steers.Count;
        for (var i = 0; i < 3; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.Perception.SetObservations(FollowRuntimeFixture.Cam3, []);
            fixture.AdvanceTick();
        }

        Assert.Equal(steersBefore + 3, fixture.Cam3Transport.Steers.Count);
        for (var i = steersBefore; i < fixture.Cam3Transport.Steers.Count; i++)
        {
            Assert.Equal(0, fixture.Cam3Transport.Steers[i].PanVelocity);
            Assert.Equal(0, fixture.Cam3Transport.Steers[i].TiltVelocity);
            Assert.Equal((int)Math.Round(lostPose.ZoomPosition, MidpointRounding.AwayFromZero),
                fixture.Cam3Transport.Steers[i].ZoomCounts);
        }

        Assert.Equal(lostPose, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).Pose);
        Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.lost");
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task Reacquiring_the_same_identity_resumes_without_a_jump()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        var lostPose = await DriveToLostAsync(fixture);

        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Red)]);
        fixture.AdvanceTick();

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, state.State);
        Assert.Null(state.Reason);
        Assert.True(Math.Abs(state.Pose!.PanDegrees - lostPose.PanDegrees) < 0.5,
            $"re-acquisition jumped {state.Pose.PanDegrees - lostPose.PanDegrees:0.000} deg in one tick");
        var reacquired = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.reacquired");
        Assert.Equal(FollowRuntimeFixture.Cam3, reacquired.Fields!["camera"]);
        Assert.Equal("Following", reacquired.Fields["state"]);
        Assert.Equal("Resumed", reacquired.Fields["outcome"]);
        var lastSteer = fixture.Cam3Transport.Steers[^1];
        Assert.True(lastSteer.PanVelocity > 0, "the same identity should steer again without a jump");
    }

    [Fact]
    public async Task A_different_person_is_never_adopted_while_Lost()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        var lostPose = await DriveToLostAsync(fixture);

        for (var i = 0; i < 6; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.Perception.SetObservations(
                FollowRuntimeFixture.Cam3,
                [fixture.Observe(480, TrackerTestScene.Blue)]);
            fixture.AdvanceTick();
        }

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Lost, state.State);
        Assert.Equal(lostPose, state.Pose);
        Assert.DoesNotContain(fixture.Log.Entries, item => item.EventName == "follow.reacquired");
        Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.lost");
        Assert.Empty(fixture.Perception.Stopped);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);

        // The same person coming back still re-acquires.
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.AdvanceTick();
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.reacquired");
    }

    [Fact]
    public async Task A_stale_Picture_is_no_observation_and_holds_with_a_reason()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        // No new frame arrives for more than the 2 s staleness window; perception still exposes
        // the old observation, but a stale Picture is no observation.
        for (var i = 0; i < 22; i++)
        {
            fixture.AdvanceTick();
        }

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Lost, state.State);
        Assert.Contains("stale or missing", state.Reason!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Picture", state.Reason!, StringComparison.OrdinalIgnoreCase);
        var lostEntry = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.lost");
        Assert.Contains("stale or missing", (string)lostEntry.Fields!["reason"]!, StringComparison.OrdinalIgnoreCase);

        var lostPose = state.Pose!;
        var steersBefore = fixture.Cam3Transport.Steers.Count;
        for (var i = 0; i < 3; i++)
        {
            fixture.AdvanceTick();
        }

        Assert.Equal(steersBefore + 3, fixture.Cam3Transport.Steers.Count);
        for (var i = steersBefore; i < fixture.Cam3Transport.Steers.Count; i++)
        {
            Assert.Equal(0, fixture.Cam3Transport.Steers[i].PanVelocity);
            Assert.Equal(0, fixture.Cam3Transport.Steers[i].TiltVelocity);
        }

        Assert.Equal(lostPose, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).Pose);

        // A fresh Picture with the same identity resumes.
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.reacquired");
    }

    [Fact]
    public async Task A_missing_perception_observation_is_no_observation_and_holds_with_a_reason()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        fixture.Perception.SetObservations(FollowRuntimeFixture.Cam3, null);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Lost, state.State);
        Assert.Contains("stale or missing", state.Reason!, StringComparison.OrdinalIgnoreCase);
        var lastSteer = fixture.Cam3Transport.Steers[^1];
        Assert.Equal(0, lastSteer.PanVelocity);
        Assert.Equal(0, lastSteer.TiltVelocity);
        Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.lost");
    }

    [Fact]
    public async Task A_perception_fault_disables_Follow_with_a_reason_and_stops_the_camera()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        var steersBefore = fixture.Cam3Transport.Steers.Count;

        fixture.Perception.SetFault(FollowRuntimeFixture.Cam3, "model exploded");
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.Empty(fixture.Runtime.FollowingCameras);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.PerceptionFault, state.StopCause);
        Assert.Contains("perception fault", state.Reason!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("model exploded", state.Reason!, StringComparison.OrdinalIgnoreCase);

        var stopped = fixture.Log.Entries.Last(item => item.EventName == "follow.stopped");
        Assert.Equal(nameof(SafetyStopCause.PerceptionFault), stopped.Fields!["cause"]);
        Assert.Equal("Stopped", stopped.Fields["outcome"]);
        Assert.Contains("model exploded", (string)stopped.Fields["reason"]!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "safety.stop" &&
            item.Fields!["cause"] as string == nameof(SafetyStopCause.PerceptionFault));

        // Recovery of perception does not resurrect the stopped Follow.
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        for (var i = 0; i < 3; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
        }

        Assert.Equal(steersBefore, fixture.Cam3Transport.Steers.Count);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Stopped, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);

        // A fresh start is required and works.
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
    }

    [Fact]
    public async Task An_offline_camera_ends_Follow_stops_and_queued_motion_never_resumes()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        var steersBefore = fixture.Cam3Transport.Steers.Count;
        fixture.Cam3Transport.QueuedMoves = 2;

        fixture.Cam3Transport.SetState(CameraConnectionState.Offline);

        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.Equal(0, fixture.Cam3Transport.QueuedMoves);
        Assert.Equal(2, fixture.Cam3Transport.DroppedMoves);
        Assert.Empty(fixture.Runtime.FollowingCameras);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.Offline, state.StopCause);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "follow.stopped" &&
            item.Fields!["cause"] as string == nameof(SafetyStopCause.Offline));

        // The camera returns online with a fresh Picture and a person: nothing resumes on its own.
        fixture.Cam3Transport.SetState(CameraConnectionState.Online);
        fixture.Cam3Transport.LastPosition = new CameraPosition(500, 600, 700);
        for (var i = 0; i < 5; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
        }

        Assert.Equal(steersBefore, fixture.Cam3Transport.Steers.Count);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Stopped, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
    }

    [Fact]
    public async Task An_unknown_switcher_ends_Follow_stops_and_never_resumes_when_it_returns()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(480, TrackerTestScene.Red)]);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        var steersBefore = fixture.Cam3Transport.Steers.Count;

        fixture.Switcher.Unknown();

        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.Empty(fixture.Runtime.FollowingCameras);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.SwitcherUnknown, state.StopCause);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "follow.stopped" &&
            item.Fields!["cause"] as string == nameof(SafetyStopCause.SwitcherUnknown));

        fixture.Switcher.Stable(live: 1, next: 3);
        for (var i = 0; i < 5; i++)
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.AdvanceTick();
        }

        Assert.Equal(steersBefore, fixture.Cam3Transport.Steers.Count);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Stopped, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
    }
}
