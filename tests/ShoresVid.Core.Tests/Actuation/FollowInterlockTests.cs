using ShoresVid.Core.Actuation;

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
        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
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
        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
        Assert.IsType<CommandOutcome.Refused>(steering);
    }

    [Fact]
    public async Task A_manual_zoom_keeps_Follow_and_reports_the_retarget()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var outcome = await fixture.Service.ZoomAsync(GuardFixture.Cam3, 50);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("Follow is still running on Cam-3", applied.Message);
        Assert.Contains("Wide", applied.Message);
        Assert.Equal("wide-cam-3", fixture.Service.FollowShot(GuardFixture.Cam3));

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
        Assert.IsType<CommandOutcome.Applied>(steering);
    }

    [Fact]
    public async Task Follow_steering_on_Live_is_exempt_from_the_confirmation()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var prompt = await fixture.Service.StartFollowAsync(GuardFixture.Cam1);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam1, 10, 0);

        Assert.IsType<CommandOutcome.Applied>(steering);
        var move = Assert.Single(fixture.Cam1Transport.Moves);
        Assert.Equal(1010, move.PanCounts);
    }

    [Fact]
    public async Task Follow_steering_outside_Next_or_Live_is_refused_and_stops_Follow()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        await fixture.Service.StartFollowAsync(GuardFixture.Cam3);
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("no longer on Next or Live", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);

        var again = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
        Assert.Contains("not following", Assert.IsType<CommandOutcome.Refused>(again).Message);
    }

    [Fact]
    public async Task Follow_steering_without_Follow_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.SteerFollowAsync(GuardFixture.Cam1, 10, 0);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("not following", refused.Message);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Starting_Follow_on_a_camera_neither_Next_nor_Live_is_refused()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.StartFollowAsync(GuardFixture.Cam3);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("neither on Next nor on Live", refused.Message);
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

        var steering = await fixture.Service.SteerFollowAsync(GuardFixture.Cam3, 10, 0);
        Assert.Contains("not following", Assert.IsType<CommandOutcome.Refused>(steering).Message);
    }

    [Fact]
    public async Task A_Follow_pruned_by_a_Cut_is_logged_once_with_its_camera_and_reason()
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
        Assert.Equal("Stopped", entry.Fields["outcome"]);
    }
}
