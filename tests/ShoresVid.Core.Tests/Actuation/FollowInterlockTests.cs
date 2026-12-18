using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Tests.Actuation;

public class FollowInterlockTests
{
    [Fact]
    public async Task A_manual_pan_tilt_ends_Follow_and_says_so()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        Assert.IsType<CommandOutcome.Applied>(await fixture.Service.StartFollowAsync(GuardFixture.Cam3));

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 0);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("Follow on Cam-3 ended", applied.Message);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("VolunteerStop", stop.Fields!["cause"]);
        Assert.Equal("Delivered", stop.Fields["outcome"]);
        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);
        Assert.Contains("not following", Assert.IsType<CommandOutcome.Refused>(steering).Message);
    }

    [Fact]
    public async Task A_shot_recall_ends_Follow_and_says_so()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam3, "wide-cam-3");

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("a shot recall ends Follow", applied.Message);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);
        Assert.IsType<CommandOutcome.Refused>(steering);
    }

    [Fact]
    public async Task A_manual_zoom_keeps_Follow_and_retargets_the_nearest_shots_size()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var outcome = await fixture.Service.ZoomAsync(GuardFixture.Cam3, 50);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("Follow is still running on Cam-3", applied.Message);
        Assert.Contains("Wide", applied.Message);
        Assert.Contains("waist", applied.Message);
        Assert.Equal("wide-cam-3", fixture.Service.FollowShot(GuardFixture.Cam3));
        Assert.Equal(ShotSize.Waist, fixture.Service.FollowShotSize(GuardFixture.Cam3));
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 750);
        Assert.IsType<CommandOutcome.Applied>(steering);
    }

    [Fact]
    public async Task A_manual_zoom_whose_nearest_shot_has_no_size_keeps_the_size_and_says_so()
    {
        var shots = new[]
        {
            new ShotConfig("sized", GuardFixture.Cam3, "Waist", 400, 500, 700, ShotSize.Waist),
            new ShotConfig("plain", GuardFixture.Cam3, "Plain", 400, 500, 850),
        };
        var fixture = new GuardFixture(live: 1, next: 3, shots: shots);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        Assert.IsType<CommandOutcome.Applied>(await fixture.Service.ZoomAsync(GuardFixture.Cam3, 50));
        Assert.Equal(ShotSize.Waist, fixture.Service.FollowShotSize(GuardFixture.Cam3));

        var outcome = await fixture.Service.ZoomAsync(GuardFixture.Cam3, 100);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("unchanged", applied.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Plain", applied.Message);
        Assert.Equal(ShotSize.Waist, fixture.Service.FollowShotSize(GuardFixture.Cam3));
        Assert.True(fixture.Service.IsFollowing(GuardFixture.Cam3));
    }

    [Fact]
    public async Task Follow_steering_on_Live_is_exempt_from_the_confirmation()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var prompt = await fixture.Service.StartFollowAsync(GuardFixture.Cam1);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam1, 10, 0, 3000);

        Assert.IsType<CommandOutcome.Applied>(steering);
        var steer = Assert.Single(fixture.Cam1Transport.Steers);
        Assert.Equal(new FollowSteerCall(10, 0, 3000), steer);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Stop_Follow_needs_no_confirmation_for_a_following_Live_camera_not_on_Next()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var prompt = await fixture.Service.StartFollowAsync(GuardFixture.Cam1);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);
        fixture.Switcher.Stable(live: 1, next: 3);

        var outcome = await fixture.Service.StopFollowAsync(GuardFixture.Cam1);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Equal(SafetyStopCause.VolunteerStop, applied.Cause);
        Assert.Equal(SafetyStopDelivery.Delivered, applied.Delivery);
        Assert.True(applied.Delivered);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam1));
        Assert.Equal(1, fixture.Cam1Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal(GuardFixture.Cam1, stop.Fields!["camera"]);
        Assert.Equal("VolunteerStop", stop.Fields["cause"]);
        Assert.Equal("Delivered", stop.Fields["outcome"]);
        Assert.Contains("acknowledged the stop", stop.Message);
    }

    [Fact]
    public async Task Stop_Follow_reports_an_undelivered_stop_instead_of_assuming_it()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Cam3Transport.StopResult =
            new CameraMoveResult(CameraMoveOutcome.TimedOut, "no reply to stop");

        var outcome = await fixture.Service.StopFollowAsync(GuardFixture.Cam3);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("did not confirm", applied.Message);
        Assert.Equal(SafetyStopDelivery.Undelivered, applied.Delivery);
        Assert.False(applied.Delivered);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("Undelivered", stop.Fields!["outcome"]);
        Assert.Contains("no reply to stop", stop.Message);
    }

    [Fact]
    public async Task Stop_Follow_still_stops_when_the_switcher_is_unknown()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Switcher.Unknown();

        var outcome = await fixture.Service.StopFollowAsync(GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
    }

    [Fact]
    public async Task Follow_steering_outside_Next_or_Live_is_refused_and_stops_Follow()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("no longer on Next or Live", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Steers);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("LeftNextOrLive", stop.Fields!["cause"]);

        var again = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);
        Assert.Contains("not following", Assert.IsType<CommandOutcome.Refused>(again).Message);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task Follow_steering_without_Follow_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam1, 10, 0, 1500);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("not following", refused.Message);
        Assert.Empty(fixture.Cam1Transport.Moves);
        Assert.Empty(fixture.Cam1Transport.Steers);
    }

    [Fact]
    public async Task Follow_steering_with_an_unknown_switcher_is_refused_ends_Follow_and_stops()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Switcher.Unknown();

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("switcher state is unknown", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Steers);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("SwitcherUnknown", stop.Fields!["cause"]);
        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.refused");
        Assert.Contains("switcher state is unknown", (string)entry.Fields!["reason"]!);
    }

    [Fact]
    public async Task Follow_steering_with_an_offline_camera_is_refused_ends_Follow_and_stops()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Cam3Transport.State = CameraConnectionState.Offline;

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("offline", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Steers);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("Offline", stop.Fields!["cause"]);
    }

    [Fact]
    public async Task Follow_steering_with_a_zoom_target_outside_travel_is_refused_and_moves_nothing()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 0x4001);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("outside the position range", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Steers);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
        Assert.True(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.refused");
    }

    [Fact]
    public async Task Follow_steering_that_would_push_past_the_reported_position_range_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Cam3Transport.LastPosition = new CameraPosition(65530, 600, 700);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam3Transport.Steers);
        Assert.True(fixture.Service.IsFollowing(GuardFixture.Cam3));
    }

    [Fact]
    public async Task Follow_steering_that_is_permitted_reaches_the_transport_and_keeps_Follow_running()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, -12, 5, 1234);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        var steer = Assert.Single(fixture.Cam3Transport.Steers);
        Assert.Equal(new FollowSteerCall(-12, 5, 1234), steer);
        Assert.True(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
    }

    [Fact]
    public async Task Starting_Follow_on_a_camera_neither_Next_nor_Live_is_refused()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("neither on Next nor on Live", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Steers);
    }

    [Fact]
    public async Task Starting_Follow_on_the_fixed_source_is_refused_and_sends_nothing()
    {
        var fixture = new GuardFixture(live: 1, next: 2);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Maki);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("fixed source", refused.Message);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Maki));
    }

    [Fact]
    public async Task Starting_Follow_on_an_offline_camera_is_refused_and_sends_nothing()
    {
        var fixture = new GuardFixture(live: 1, next: 3, state: CameraConnectionState.Offline);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("offline", refused.Message);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Steers);
    }

    [Fact]
    public async Task Starting_Follow_when_the_switcher_is_unknown_is_refused_and_sends_nothing()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        fixture.Switcher.Unknown();

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task Starting_Follow_when_Next_equals_Live_needs_a_single_use_confirmation()
    {
        var fixture = new GuardFixture(live: 3, next: 3);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
        Assert.Equal(GuardFixture.Cam3, request.CameraId);
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));

        fixture.Service.Cancel(request.Token);
        Assert.IsType<CommandOutcome.Refused>(
            await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command));
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));

        var second = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        var secondRequest = Assert.IsType<CommandOutcome.NeedsConfirmation>(second).Request;
        fixture.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.IsType<CommandOutcome.Refused>(
            await fixture.Service.ConfirmAsync(secondRequest.Token, secondRequest.CameraId, secondRequest.Command));
        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));

        var third = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        var thirdRequest = Assert.IsType<CommandOutcome.NeedsConfirmation>(third).Request;
        Assert.IsType<CommandOutcome.Applied>(
            await fixture.Service.ConfirmAsync(thirdRequest.Token, thirdRequest.CameraId, thirdRequest.Command));
        Assert.True(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.IsType<CommandOutcome.Refused>(
            await fixture.Service.ConfirmAsync(thirdRequest.Token, thirdRequest.CameraId, thirdRequest.Command));
    }

    [Fact]
    public async Task Starting_Follow_on_the_camera_on_Live_needs_confirmation()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam1);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
        Assert.Contains("CAM-1 IS ON LIVE", request.Headline);
        Assert.Contains("start Follow on Cam-1", request.Detail);
    }

    [Fact]
    public async Task Moving_one_camera_never_touches_another_cameras_Follow()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var prompt = await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
        Assert.IsType<CommandOutcome.Applied>(steering);
    }

    [Fact]
    public async Task A_camera_left_behind_by_a_switcher_change_stops_following()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Switcher.Stable(live: 1, next: 2);

        // Any later operator command notices the camera is no longer Next or Live.
        await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0, 1500);
        Assert.Contains("not following", Assert.IsType<CommandOutcome.Refused>(steering).Message);
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("LeftNextOrLive", stop.Fields!["cause"]);
    }

    [Fact]
    public async Task A_switcher_change_ends_Follow_and_stops_without_waiting_for_another_command()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        fixture.Switcher.Stable(live: 1, next: 2);

        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("LeftNextOrLive", stop.Fields!["cause"]);
        Assert.Equal("Delivered", stop.Fields["outcome"]);
    }

    [Fact]
    public async Task An_unknown_switcher_ends_Follow_and_stops_without_waiting_for_a_steering_tick()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        fixture.Switcher.Unknown();

        Assert.False(fixture.Service.IsFollowing(GuardFixture.Cam3));
        Assert.Equal(1, fixture.Cam3Transport.StopCalls);
        var stop = Assert.Single(fixture.Log.Entries, item => item.EventName == "safety.stop");
        Assert.Equal("SwitcherUnknown", stop.Fields!["cause"]);
    }

    [Fact]
    public async Task A_Follow_pruned_by_a_Cut_is_logged_once_with_its_camera_reason_and_cause()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        fixture.Switcher.Stable(live: 1, next: 2);
        await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);

        var entry = Assert.Single(
            fixture.Log.Entries,
            item => item.EventName == "actuation.follow.stopped");
        Assert.Equal(GuardFixture.Cam3, entry.Fields!["camera"]);
        Assert.Contains("no longer on Next or Live", (string)entry.Fields["reason"]!);
        Assert.Equal("LeftNextOrLive", entry.Fields["cause"]);
        Assert.Equal("Stopped", entry.Fields["outcome"]);
    }
}
