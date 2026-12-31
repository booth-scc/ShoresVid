using ShoresVid.App.Operator;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Safety;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The screen reports the safety supervisor's cause, not one inferred from the last button. Calls
/// arrive on the supervisor's thread, so they queue and the refresh drains them on the UI thread.
/// </summary>
public class OperatorSafetyNoticeTests
{
    [Fact]
    public void A_delivered_offline_stop_names_the_camera_the_cause_and_the_acknowledgement()
    {
        var safety = new FakeSafetyStops();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            safetyStops: safety);

        safety.Raise(SafetyStopCause.Offline, SafetyStopDelivery.Delivered);
        screen.Refresh();

        Assert.Contains("Cam-3 stopped", screen.NoticeText);
        Assert.Contains("control link went offline", screen.NoticeText);
        Assert.Contains("acknowledged the stop", screen.NoticeText);
    }

    [Fact]
    public void An_undelivered_stop_reports_the_transport_reason_rather_than_silence()
    {
        var safety = new FakeSafetyStops();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            safetyStops: safety);

        safety.Raise(
            SafetyStopCause.WentLive,
            SafetyStopDelivery.Undelivered,
            "no reply to stop");
        screen.Refresh();

        Assert.Contains("camera went Live", screen.NoticeText);
        Assert.Contains("not confirmed", screen.NoticeText);
        Assert.Contains("no reply to stop", screen.NoticeText);
    }

    [Theory]
    [InlineData(SafetyStopCause.VolunteerStop, "volunteer stopped Follow")]
    [InlineData(SafetyStopCause.LeftNextOrLive, "no longer on Next or Live")]
    [InlineData(SafetyStopCause.SwitcherUnknown, "switcher state is unknown")]
    [InlineData(SafetyStopCause.PerceptionFault, "perception faulted while following")]
    public void A_Follow_stop_cause_is_reported_in_the_notice(SafetyStopCause cause, string expected)
    {
        var safety = new FakeSafetyStops();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            safetyStops: safety);

        safety.Raise(cause, SafetyStopDelivery.Delivered);
        screen.Refresh();

        Assert.Contains("Cam-3 stopped", screen.NoticeText);
        Assert.Contains(expected, screen.NoticeText);
        Assert.Contains("acknowledged the stop", screen.NoticeText);
    }

    [Fact]
    public void The_notice_and_the_Follow_panel_use_the_same_cause_wording_for_every_cause()
    {
        var expected = new Dictionary<SafetyStopCause, string>
        {
            [SafetyStopCause.Quit] = "ShoresVid is closing",
            [SafetyStopCause.NextChanged] = "the switcher moved Next to another camera",
            [SafetyStopCause.WentLive] = "the camera went Live",
            [SafetyStopCause.LeaseLost] = "the control stopped renewing",
            [SafetyStopCause.Released] = "the control was released",
            [SafetyStopCause.Offline] = "the camera's control link went offline",
            [SafetyStopCause.VolunteerStop] = "the volunteer stopped Follow",
            [SafetyStopCause.LeftNextOrLive] = "the camera is no longer on Next or Live",
            [SafetyStopCause.SwitcherUnknown] = "the switcher state is unknown",
            [SafetyStopCause.PerceptionFault] = "perception faulted while following",
        };

        Assert.Equal(
            Enum.GetValues<SafetyStopCause>().OrderBy(cause => cause),
            expected.Keys.OrderBy(cause => cause));

        foreach (var (cause, wording) in expected)
        {
            var follow = new FakeFollowRuntime();
            follow.SetState(
                TestConfig.Cam3,
                FollowState.Stopped,
                ShotSize.Waist,
                reason: null,
                cause: cause);
            var safety = new FakeSafetyStops();
            var screen = ScreenFactory.Create(
                Stable(1, 3),
                TestConfig.OnlineCommands(),
                ScreenFactory.HealthyPreviews(),
                safetyStops: safety,
                follow: follow);

            safety.Raise(cause, SafetyStopDelivery.Delivered);
            screen.Refresh();

            var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
            Assert.Contains(wording, screen.NoticeText, StringComparison.Ordinal);
            Assert.Contains(wording, row.StatusText, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData((SafetyStopCause)999)]
    public void A_missing_or_unknown_cause_uses_the_fallback_wording_on_the_panel_and_tile(SafetyStopCause? cause)
    {
        const string fallback = "the camera was stopped";
        Assert.Equal(fallback, SafetyStopText.Cause(cause));
        Assert.Equal(fallback, FollowDisplay.DescribeStop(cause, null));

        var follow = new FakeFollowRuntime();
        follow.SetState(
            TestConfig.Cam3,
            FollowState.Stopped,
            ShotSize.Waist,
            reason: null,
            cause: cause);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            follow: follow);

        var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.Contains($"Follow stopped: {fallback}", row.StatusText, StringComparison.Ordinal);
        Assert.Contains($"Follow stopped: {fallback}", tile.FollowText, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_cause_is_reported_in_the_notice_with_the_same_fallback_wording()
    {
        var safety = new FakeSafetyStops();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            safetyStops: safety);

        safety.Raise((SafetyStopCause)999, SafetyStopDelivery.Delivered);
        screen.Refresh();

        Assert.Contains("Cam-3 stopped: the camera was stopped.", screen.NoticeText, StringComparison.Ordinal);
        Assert.Contains("acknowledged the stop", screen.NoticeText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_skipped_stop_changes_nothing_on_screen()
    {
        var safety = new FakeSafetyStops();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            safetyStops: safety);

        safety.Raise(SafetyStopCause.NextChanged, SafetyStopDelivery.Skipped);
        screen.Refresh();

        Assert.False(screen.HasNotice);
    }

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }
}
