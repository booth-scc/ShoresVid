using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: Follow lifecycle through the runtime and the Actuation guard. Follow belongs to its
/// Camera: it carries through a Cut/Fade to Live, ends when the Camera leaves Next/Live, ends on a
/// manual pan/tilt or Shot recall, and keeps running on a manual zoom by retargeting the shot size.
/// </summary>
public class FollowRuntimeLifecycleTests
{
    [Fact]
    public async Task Follow_carries_through_a_Fade_or_Cut_to_Live()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Red)]);

        // A Fade is in progress; the camera is on Next and its picture is already going Live.
        fixture.Switcher.InTransition(live: 1, next: 3);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        var duringFade = fixture.Cam3Transport.Steers.Count;
        Assert.True(duringFade > 0);
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);

        // The Fade completes: Live and Next swap.
        fixture.Switcher.Stable(live: 3, next: 1);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        Assert.Empty(fixture.Perception.Stopped);
        Assert.True(fixture.Cam3Transport.Steers.Count > duringFade);
        Assert.DoesNotContain(fixture.Log.Entries, item => item.EventName == "follow.stopped");
    }

    [Fact]
    public async Task Follow_carries_through_a_Cut_to_Live()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Red)]);

        // A Cut swaps Live and Next: the followed Camera moves from Next to Live.
        fixture.Switcher.Stable(live: 3, next: 1);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();

        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        Assert.Empty(fixture.Perception.Stopped);
        Assert.NotEmpty(fixture.Cam3Transport.Steers);
        Assert.DoesNotContain(fixture.Log.Entries, item => item.EventName == "follow.stopped");
    }

    [Fact]
    public async Task A_camera_left_off_Next_and_Live_ends_Follow_and_is_stopped()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        fixture.Switcher.Stable(live: 1, next: 2);

        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.LeftNextOrLive, state.StopCause);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        Assert.Empty(fixture.Runtime.FollowingCameras);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "follow.stopped" &&
            item.Fields!["camera"] as string == FollowRuntimeFixture.Cam3 &&
            item.Fields!["cause"] as string == nameof(SafetyStopCause.LeftNextOrLive) &&
            item.Fields!["outcome"] as string == "Stopped");

        var steers = fixture.Cam3Transport.Steers.Count;
        fixture.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(steers, fixture.Cam3Transport.Steers.Count);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task A_manual_pan_tilt_ends_Follow_and_stops_the_Camera()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var nudge = await fixture.Service.NudgeAsync(FollowRuntimeFixture.Cam3, 10, 0);
        Assert.IsType<CommandOutcome.Applied>(nudge);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));

        fixture.AdvanceTick();
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.VolunteerStop, state.StopCause);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "follow.stopped" &&
            item.Fields!["cause"] as string == nameof(SafetyStopCause.VolunteerStop));

        fixture.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(fixture.Cam3Transport.Steers);
    }

    [Fact]
    public async Task A_shot_recall_ends_Follow_and_stops_the_Camera()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var recall = await fixture.Service.RecallAsync(FollowRuntimeFixture.Cam3, "full-cam-3");
        Assert.IsType<CommandOutcome.Applied>(recall);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));

        fixture.AdvanceTick();
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Stopped, state.State);
        Assert.Equal(SafetyStopCause.VolunteerStop, state.StopCause);
        Assert.Contains(FollowRuntimeFixture.Cam3, fixture.Perception.Stopped);
        fixture.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(fixture.Cam3Transport.Steers);
    }

    [Fact]
    public async Task A_manual_zoom_keeps_Follow_running_and_retargets_or_reports_unchanged()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.ObserveStandingAtWaist(320, FramingRule.DefaultEyeLineFraction * PreviewGeometry.DefaultHeight)]);
        Assert.Equal(ShotSize.Waist, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).ShotSize);
        Assert.Equal(
            FramingRule.WaistShotScale,
            fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).Rule!.ShotScale);

        // Zoom 700 -> 750: nearest saved Shot is "Close" at 800 with a declared close size.
        var first = await fixture.Service.ZoomAsync(FollowRuntimeFixture.Cam3, 50);
        var applied = Assert.IsType<CommandOutcome.Applied>(first);
        Assert.Contains("Close", applied.Message);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);

        fixture.AdvanceTick();
        var retargeted = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, retargeted.State);
        Assert.Equal(ShotSize.Close, retargeted.ShotSize);
        Assert.Equal(FramingRule.CloseShotScale, retargeted.Rule!.ShotScale);
        Assert.Empty(fixture.Perception.Stopped);
        var retargetLog = fixture.Log.Entries.Last(item => item.EventName == "follow.shot-size");
        Assert.Equal("Retargeted", retargetLog.Fields!["outcome"]);
        Assert.Equal("close", retargetLog.Fields["shot-size"]);
        Assert.Equal(FollowRuntimeFixture.Cam3, retargetLog.Fields["camera"]);

        // Zoom 700 -> 850: nearest saved Shot is "Plain" at 860 with no declared size.
        var second = await fixture.Service.ZoomAsync(FollowRuntimeFixture.Cam3, 150);
        var unchanged = Assert.IsType<CommandOutcome.Applied>(second);
        Assert.Contains("unchanged", unchanged.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));

        fixture.AdvanceTick();
        var afterUnchanged = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, afterUnchanged.State);
        Assert.Equal(ShotSize.Close, afterUnchanged.ShotSize);
        Assert.Equal(FramingRule.CloseShotScale, afterUnchanged.Rule!.ShotScale);
        Assert.Empty(fixture.Perception.Stopped);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        var unchangedLog = fixture.Log.Entries.Last(item => item.EventName == "follow.shot-size");
        Assert.Equal("Unchanged", unchangedLog.Fields!["outcome"]);
        Assert.Contains("no declared size", (string)unchangedLog.Fields["reason"]!, StringComparison.Ordinal);

        fixture.PublishFresh(FollowRuntimeFixture.Cam3);
        fixture.AdvanceTick();
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(new[] { FollowRuntimeFixture.Cam3 }, fixture.Runtime.FollowingCameras);
    }
}
