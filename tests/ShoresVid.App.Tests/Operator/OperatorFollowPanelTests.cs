using System.Reflection;
using System.Xml.Linq;
using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The Follow panel on the operator screen. The screen drives Follow only through the
/// <see cref="IFollowRuntime"/> port, renders its snapshot per Camera on the panel and the tiles,
/// and copies the Actuation guard's Live confirmation verbatim. No test needs a camera, ATEM, NDI
/// source or volunteer.
/// </summary>
public class OperatorFollowPanelTests
{
    [Fact]
    public async Task The_panel_replaces_the_placeholder_and_offers_Start_only_for_the_Camera_on_Next()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = new FakeFollowRuntime();
        var screen = Screen(follow, Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        Assert.False(string.IsNullOrWhiteSpace(screen.Follow.Heading));
        Assert.Contains("Handoff", screen.Follow.GuidanceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("two deliberate actions", screen.Follow.GuidanceText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            ["Cam-1", "Cam-2S Maki", "Cam-3", "Cam-4"],
            screen.Follow.Rows.Select(row => row.Name));

        var cam1 = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1);
        var maki = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Maki);
        var cam3 = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3);
        var cam4 = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam4);

        Assert.True(cam3.IsNext);
        Assert.True(cam3.ShowsStart);
        Assert.True(cam3.ShowsStop is false);
        Assert.False(cam1.ShowsStart);
        Assert.False(cam4.ShowsStart);
        Assert.False(maki.ShowsStart);
        Assert.False(maki.ShowsStop);
        Assert.True(maki.IsFixed);
        Assert.Contains("fixed", maki.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("never follows", maki.StatusText, StringComparison.OrdinalIgnoreCase);

        await screen.StartFollowAsync();

        Assert.Equal([TestConfig.Cam3], follow.StartCalls);
        Assert.False(screen.HasPendingConfirmation);
        Assert.True(cam3.IsFollowing);
        Assert.Equal("FOLLOWING", cam3.BadgeText);
        Assert.False(cam3.ShowsStart);
        Assert.True(cam3.ShowsStop);
        Assert.Contains("Follow", screen.NoticeText, StringComparison.OrdinalIgnoreCase);

        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.True(tile.IsFollowing);
        Assert.Equal("FOLLOWING", tile.FollowBadgeText);
        Assert.Contains("Following", tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task Starting_Follow_on_Next_starts_without_confirmation_and_does_not_move_the_Camera()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = new FakeFollowRuntime();
        var safety = new FakeSafetyStops();
        var screen = Screen(follow, Stable(1, 3), commands, ScreenFactory.HealthyPreviews(), safetyStops: safety);

        await screen.StartFollowAsync();

        Assert.Equal([TestConfig.Cam3], follow.StartCalls);
        Assert.Null(screen.PendingConfirmation);
        Assert.Empty(commands.Calls);
        Assert.Empty(safety.Begins);
        Assert.Contains("Applied", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(1, 3)]
    public async Task Starting_Follow_on_Live_or_Next_equal_Live_shows_the_guards_confirmation_verbatim(
        int live,
        int next)
    {
        var clock = new FakeClock();
        var switcher = live == next ? Stable(live, next) : Transition(live, next);
        var commands = TestConfig.OnlineCommands();
        var follow = new FakeFollowRuntime
        {
            StartConfirmation = cameraId => new ConfirmationRequest(
                "follow-token",
                cameraId,
                CameraCommand.StartFollow(),
                "CAM-3 IS ON LIVE",
                "Cam-3 is the camera on Live. Follow will steer it continuously while it is on Live.",
                "Yes — start Follow on Cam-3",
                "Cancel — leave Cam-3 untouched",
                clock.Now.AddSeconds(5)),
        };
        var screen = Screen(follow, switcher, commands, ScreenFactory.HealthyPreviews(), clock: clock);

        await screen.StartFollowAsync();

        Assert.True(screen.HasPendingConfirmation);
        var pending = screen.PendingConfirmation!;
        Assert.Equal("follow-token", pending.Token);
        Assert.Equal(TestConfig.Cam3, pending.CameraId);
        Assert.Equal(CameraCommand.StartFollow(), pending.Command);
        Assert.Equal("CAM-3 IS ON LIVE", pending.Headline);
        Assert.Equal(
            "Cam-3 is the camera on Live. Follow will steer it continuously while it is on Live.",
            pending.Detail);
        Assert.Equal("Yes — start Follow on Cam-3", pending.ConfirmText);
        Assert.Equal("Cancel — leave Cam-3 untouched", pending.CancelText);
        Assert.Equal(clock.Now.AddSeconds(5), pending.ExpiresAt);
        Assert.False(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.Empty(commands.ConfirmedTokens);
        Assert.Equal("", screen.NoticeText);
    }

    [Fact]
    public async Task Cancelling_the_Live_Follow_confirmation_leaves_the_Camera_untouched_and_does_not_start_Follow()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = LiveFollowConfirmation();
        var screen = Screen(
            follow,
            Stable(3, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.StartFollowAsync();
        Assert.True(screen.HasPendingConfirmation);

        screen.Cancel();

        Assert.False(screen.HasPendingConfirmation);
        Assert.Equal(["follow-token"], follow.CancelCalls);
        Assert.Empty(follow.ConfirmCalls);
        Assert.False(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.Empty(commands.Calls);
        Assert.Empty(commands.ConfirmedTokens);
        Assert.Contains("nothing moved", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Confirming_a_Live_Follow_start_starts_Follow_through_the_runtime_without_arming_manual_controls()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = LiveFollowConfirmation();
        var safety = new FakeSafetyStops();
        var screen = Screen(
            follow,
            Stable(3, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock(),
            safetyStops: safety);

        await screen.StartFollowAsync();
        var pending = screen.PendingConfirmation!;

        await screen.ConfirmAsync();

        Assert.Equal(
            [(pending.Token, pending.CameraId, pending.Command)],
            follow.ConfirmCalls);
        Assert.False(screen.HasPendingConfirmation);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).IsFollowing);
        Assert.Empty(safety.Begins);
        Assert.Empty(safety.Renews);
        Assert.True(screen.Controls.IsEnabled);
        Assert.Contains("Cam-3", screen.Controls.Heading);
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task Stop_is_shown_and_works_for_a_following_Live_Camera_that_is_not_on_Next_with_no_confirmation()
    {
        var follow = new FakeFollowRuntime();
        follow.SetState(TestConfig.Cam3, FollowState.Following, ShotSize.Waist);
        var screen = Screen(follow, Stable(3, 1), TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        var cam3 = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3);
        Assert.True(cam3.IsLive);
        Assert.False(cam3.IsNext);
        Assert.True(cam3.ShowsStop);
        Assert.False(cam3.ShowsStart);

        await screen.StopFollowAsync(TestConfig.Cam3);

        Assert.Equal([TestConfig.Cam3], follow.StopCalls);
        Assert.Null(screen.PendingConfirmation);
        Assert.False(cam3.IsFollowing);
        Assert.Contains("volunteer stopped Follow", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("acknowledged the stop", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_supervisor_stop_notice_names_the_cause_and_delivery_and_clears_the_Follow_state()
    {
        var follow = new FakeFollowRuntime();
        var safety = new FakeSafetyStops();
        var switcher = Stable(1, 3);
        var screen = Screen(follow, switcher, TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews(), safetyStops: safety);
        await screen.StartFollowAsync();
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);

        switcher.Stable(1, 4);
        follow.SetState(
            TestConfig.Cam3,
            FollowState.Stopped,
            ShotSize.Waist,
            reason: "it is no longer on Next or Live after a Cut or staging change",
            cause: SafetyStopCause.LeftNextOrLive);
        safety.Raise(
            SafetyStopCause.LeftNextOrLive,
            SafetyStopDelivery.Delivered,
            "the fake camera acknowledged the stop",
            cameraId: TestConfig.Cam3);
        screen.Refresh();

        var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.False(row.IsFollowing);
        Assert.False(row.ShowsStop);
        Assert.Contains("no longer on Next or Live", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Follow stopped", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no longer on Next or Live", tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cam-3 stopped", screen.NoticeText);
        Assert.Contains("no longer on Next or Live", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("acknowledged the stop", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Tiles_and_the_panel_show_Lost_and_estimated_geometry_in_plain_wording()
    {
        var follow = new FakeFollowRuntime();
        follow.StartEstimated = true;
        follow.SetState(
            TestConfig.Cam3,
            FollowState.Lost,
            ShotSize.Waist,
            estimated: true,
            reason: "the bound person is not in the Picture (Lost)");
        var screen = Screen(follow, Stable(1, 3), TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);

        Assert.True(row.IsFollowing);
        Assert.True(row.IsLost);
        Assert.Equal("LOST", row.BadgeText);
        Assert.Contains("Lost", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("holding the shot", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not in the Picture", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("estimated", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("estimated", row.EstimatedText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("waist", row.ShotSizeText, StringComparison.OrdinalIgnoreCase);
        Assert.True(row.ShowsStop);

        Assert.True(tile.IsFollowing);
        Assert.True(tile.IsLost);
        Assert.Equal("LOST", tile.FollowBadgeText);
        Assert.Contains("Lost", tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("estimated", tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not in the Picture", tile.FollowText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_following_camera_that_is_not_estimated_says_so_only_with_measured_geometry()
    {
        var follow = new FakeFollowRuntime();
        follow.SetState(TestConfig.Cam3, FollowState.Following, ShotSize.Full, estimated: false);
        var screen = Screen(follow, Stable(1, 3), TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
        Assert.True(row.IsFollowing);
        Assert.False(row.IsLost);
        Assert.Equal("FOLLOWING", row.BadgeText);
        Assert.Contains("Following", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("full", row.ShotSizeText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("estimated", row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.False(row.ShowEstimated);
    }

    [Fact]
    public async Task The_Maki_fixed_source_is_never_offered_Follow_and_starting_on_it_sends_nothing()
    {
        var follow = new FakeFollowRuntime();
        var screen = Screen(follow, Stable(1, 2), TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        var maki = screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Maki);
        Assert.True(maki.IsFixed);
        Assert.False(maki.ShowsStart);
        Assert.False(maki.ShowsStop);
        Assert.Contains("fixed", maki.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("never follows", maki.StatusText, StringComparison.OrdinalIgnoreCase);
        var tile = screen.Sources.Single(source => source.Id == TestConfig.Maki);
        Assert.Contains("never follows", tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.False(tile.IsFollowing);

        await screen.StartFollowAsync();

        Assert.Empty(follow.StartCalls);
        Assert.Contains("fixed", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not available", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handoff_is_two_deliberate_actions_and_two_Cameras_can_show_Following_at_once()
    {
        var follow = new FakeFollowRuntime();
        var switcher = Stable(1, 3);
        var screen = Screen(follow, switcher, TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        await screen.StartFollowAsync();
        Assert.Equal([TestConfig.Cam3], follow.StartCalls);

        // A Cut swaps Live and Next: the followed Cam-3 moves to Live and Cam-1 becomes Next.
        switcher.Stable(3, 1);
        screen.Refresh();
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.False(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1).IsFollowing);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1).ShowsStart);

        // Deliberate action 1: start Follow on the new Next. Nothing stops automatically.
        await screen.StartFollowAsync();
        Assert.Equal([TestConfig.Cam3, TestConfig.Cam1], follow.StartCalls);
        Assert.Empty(follow.StopCalls);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1).IsFollowing);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam1).IsFollowing);

        // Deliberate action 2: stop the old Camera. The new one keeps following.
        await screen.StopFollowAsync(TestConfig.Cam3);
        Assert.Equal([TestConfig.Cam3], follow.StopCalls);
        Assert.False(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1).IsFollowing);
    }

    [Fact]
    public async Task Manual_controls_keep_acting_only_on_the_Camera_on_Next_while_another_Camera_follows()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = new FakeFollowRuntime();
        follow.SetState(TestConfig.Cam3, FollowState.Following, ShotSize.Waist);
        var screen = Screen(follow, Stable(3, 1), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();

        Assert.Equal(["nudge cam-1 120 0"], commands.Calls);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam1).ShowsStart);
    }

    [Fact]
    public async Task Stop_Follow_is_not_blocked_by_an_open_confirmation_for_another_command()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam1);
        var follow = new FakeFollowRuntime();
        follow.SetState(TestConfig.Cam3, FollowState.Following, ShotSize.Waist);
        var screen = Screen(
            follow,
            Stable(3, 1),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();
        Assert.True(screen.HasPendingConfirmation);

        await screen.StopFollowAsync(TestConfig.Cam3);

        Assert.Equal([TestConfig.Cam3], follow.StopCalls);
        Assert.False(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);
        Assert.True(screen.HasPendingConfirmation);
    }

    [Theory]
    [InlineData("Refused: Follow on Cam-3 cannot start because the Camera is offline. Nothing was sent.", "offline")]
    [InlineData("Refused: Follow on Cam-3 cannot start because the calibration cannot drive it (not measured: missing mount.inverted). Nothing was sent.", "mount.inverted")]
    [InlineData("Refused: Follow on Cam-3 cannot start because the Picture is not receiving frames (no fresh Preview within 2 s). Nothing was sent.", "Picture")]
    [InlineData("Follow unavailable — perception model 'yolox_nano_person_416.onnx' was not found. Reinstall ShoresVid.", "yolox_nano_person_416.onnx")]
    public async Task A_Follow_start_refusal_is_shown_on_the_panel_tile_and_notice(string reason, string expected)
    {
        var follow = new FakeFollowRuntime();
        follow.StartRefusals[TestConfig.Cam3] = reason;
        var screen = Screen(follow, Stable(1, 3), TestConfig.OnlineCommands(), ScreenFactory.HealthyPreviews());

        await screen.StartFollowAsync();

        var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.False(row.IsFollowing);
        Assert.False(row.ShowsStop);
        Assert.True(row.ShowsStart);
        Assert.Contains(expected, row.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expected, tile.FollowText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expected, screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_Follow_failure_leaves_manual_controls_Previews_and_Shots_working()
    {
        var commands = TestConfig.OnlineCommands();
        var follow = new FakeFollowRuntime();
        follow.StartRefusals[TestConfig.Cam3] =
            "Follow unavailable — perception model 'yolox_nano_person_416.onnx' was not found in the app folder.";
        var writer = new FakeShotWriter();
        var screen = Screen(
            follow,
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);

        await screen.StartFollowAsync();
        Assert.Contains("yolox_nano_person_416.onnx", screen.NoticeText);
        Assert.Null(screen.Banner);
        Assert.True(screen.Controls.IsEnabled);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).Picture.HasFrame);

        await screen.PanPositiveAsync();
        await screen.RecallAsync("cam-3-waist");
        screen.Controls.NewShotName = "Lectern";
        await screen.SaveShotAsync();

        Assert.Equal(["nudge cam-3 120 0", "recall cam-3 cam-3-waist"], commands.Calls);
        Assert.Single(writer.Calls);
        Assert.Null(screen.Banner);
    }

    [Fact]
    public async Task When_the_switcher_is_unknown_the_panel_says_why_Follow_cannot_start_and_sends_nothing()
    {
        var follow = new FakeFollowRuntime();
        var switcher = new FakeSwitcher();
        switcher.Connecting();
        var commands = TestConfig.OnlineCommands();
        var screen = Screen(follow, switcher, commands, ScreenFactory.HealthyPreviews());

        Assert.True(screen.Follow.HasMessage);
        Assert.Contains("switcher", screen.Follow.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("connecting", screen.Follow.Message, StringComparison.OrdinalIgnoreCase);
        Assert.All(screen.Follow.Rows.Where(row => !row.IsFixed), row => Assert.False(row.ShowsStart));

        await screen.StartFollowAsync();

        Assert.Empty(follow.StartCalls);
        Assert.Empty(commands.Calls);
        Assert.Contains("switcher", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("connecting", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Starting_Follow_while_a_confirmation_is_open_says_to_finish_it_first()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var follow = new FakeFollowRuntime();
        var screen = Screen(
            follow,
            Stable(3, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();
        Assert.True(screen.HasPendingConfirmation);

        await screen.StartFollowAsync();

        Assert.Empty(follow.StartCalls);
        Assert.Equal(OperatorScreenViewModel.ConfirmationOpenNotice, screen.NoticeText);
        Assert.True(screen.HasPendingConfirmation);
    }

    [Fact]
    public void The_screen_has_no_Follow_tuning_controls()
    {
        var screenTypes = typeof(OperatorScreenViewModel).Assembly.GetExportedTypes()
            .Where(type => type.Namespace is not null &&
                           type.Namespace.StartsWith("ShoresVid.App.Operator", StringComparison.Ordinal))
            .ToArray();

        var appDirectory = TestRepository.PathTo("src", "ShoresVid.App");
        var xamlFiles = EnumerateXamlFiles(appDirectory);
        Assert.Contains(xamlFiles, file => Path.GetFileName(file) == "App.axaml");
        Assert.Contains(xamlFiles, file => Path.GetFileName(file) == "MainWindow.axaml");

        var violations = FindViewModelTuningMembers(screenTypes)
            .Concat(FindXamlTuningViolationsInDirectory(appDirectory))
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "Follow tuning surface found on the screen:" + Environment.NewLine +
            string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void The_no_tuning_guard_catches_a_mutated_slider_and_rule_property()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "ShoresVid.App.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Views"));
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "MainWindow.axaml"),
                """
                <Window xmlns="https://github.com/avaloniaui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                  <StackPanel />
                </Window>
                """);
            File.WriteAllText(
                Path.Combine(directory, "App.axaml"),
                """
                <Application xmlns="https://github.com/avaloniaui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                  <StackPanel>
                    <Slider Value="{Binding Follow.Rule}" />
                    <ComboBox ItemsSource="{Binding Follow.SpeedChoices}" />
                  </StackPanel>
                </Application>
                """);
            File.WriteAllText(
                Path.Combine(directory, "Views", "Second.axaml"),
                """
                <UserControl xmlns="https://github.com/avaloniaui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                  <NumericUpDown Value="{Binding Follow.DeadZone}" />
                </UserControl>
                """);

            var xamlViolations = FindXamlTuningViolationsInDirectory(directory).ToArray();

            Assert.Contains(xamlViolations, violation =>
                violation.Contains("App.axaml", StringComparison.Ordinal) &&
                violation.Contains("Slider", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(xamlViolations, violation =>
                violation.Contains("App.axaml", StringComparison.Ordinal) &&
                violation.Contains("Rule", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(xamlViolations, violation =>
                violation.Contains("App.axaml", StringComparison.Ordinal) &&
                violation.Contains("Speed", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(xamlViolations, violation =>
                violation.Contains("Views/Second.axaml", StringComparison.Ordinal) &&
                violation.Contains("DeadZone", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(xamlViolations, violation =>
                violation.Contains("MainWindow.axaml", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        var memberViolations = FindViewModelTuningMembers([typeof(LeakyTuningViewModel)]);
        Assert.Contains(memberViolations, violation => violation.Contains("Rule", StringComparison.Ordinal));
        Assert.Contains(memberViolations, violation => violation.Contains("Speed", StringComparison.Ordinal));
    }

    private static readonly string[] TuningTokens =
    [
        "Tune",
        "Tuning",
        "Slider",
        "DeadZone",
        "Easing",
        "LeadRoom",
        "FramingRule",
        "Rule",
        "Speed",
        "EyeLine",
        "ShotScale",
        "Horizon",
        "Acceleration",
    ];

    private static IEnumerable<string> FindViewModelTuningMembers(IEnumerable<Type> types)
    {
        const BindingFlags publicMembers =
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        foreach (var type in types)
        {
            foreach (var member in type.GetMembers(publicMembers))
            {
                foreach (var token in TuningTokens)
                {
                    if (MatchesTuningToken(member.Name, token))
                    {
                        yield return $"{type.FullName}.{member.Name} matches tuning term '{token}'";
                    }
                }
            }
        }
    }

    private static bool MatchesTuningToken(string text, string token)
    {
        var start = 0;
        while ((start = text.IndexOf(token, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = start + token.Length;
            var beforeOk = start == 0 ||
                           !char.IsLetter(text[start - 1]) ||
                           (char.IsLower(text[start - 1]) && char.IsUpper(text[start]));
            var afterOk = end == text.Length ||
                          !char.IsLower(text[end]) ||
                          (text[end] == 's' &&
                           (end + 1 == text.Length || !char.IsLower(text[end + 1])));
            if (beforeOk && afterOk)
            {
                return true;
            }

            start = end;
        }

        return false;
    }

    private static string[] EnumerateXamlFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*.axaml", SearchOption.AllDirectories)
            .Where(path =>
            {
                var relative = Path.GetRelativePath(directory, path);
                return !relative
                    .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(segment => segment is "bin" or "obj");
            })
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<string> FindXamlTuningViolationsInDirectory(string directory)
    {
        foreach (var file in EnumerateXamlFiles(directory))
        {
            var relativePath = Path.GetRelativePath(directory, file).Replace('\\', '/');
            foreach (var violation in FindXamlTuningViolations(relativePath, File.ReadAllText(file)))
            {
                yield return violation;
            }
        }
    }

    private static IEnumerable<string> FindXamlTuningViolations(string fileName, string xaml)
    {
        var document = XDocument.Parse(xaml);
        var forbiddenControls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Slider",
            "NumericUpDown",
            "ToggleSwitch",
        };

        foreach (var element in document.Descendants())
        {
            if (forbiddenControls.Contains(element.Name.LocalName))
            {
                yield return $"{fileName} contains forbidden tuning control <{element.Name.LocalName}>";
            }

            foreach (var attribute in element.Attributes())
            {
                if (!attribute.Value.Contains("Binding", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var token in TuningTokens)
                {
                    if (MatchesTuningToken(attribute.Value, token))
                    {
                        yield return
                            $"{fileName} binds {element.Name.LocalName}.{attribute.Name.LocalName} " +
                            $"to tuning term '{token}' ({attribute.Value})";
                    }
                }
            }
        }
    }

    private sealed class LeakyTuningViewModel
    {
        public double Rule { get; set; }

        public double Speed { get; set; }
    }

    private static FakeFollowRuntime LiveFollowConfirmation() => new()
    {
        StartConfirmation = cameraId => new ConfirmationRequest(
            "follow-token",
            cameraId,
            CameraCommand.StartFollow(),
            "CAM-3 IS ON LIVE",
            "Cam-3 is the camera on Live. Follow will steer it continuously while it is on Live.",
            "Yes — start Follow on Cam-3",
            "Cancel — leave Cam-3 untouched",
            new DateTimeOffset(2026, 12, 9, 20, 0, 5, TimeSpan.Zero)),
    };

    private static OperatorScreenViewModel Screen(
        FakeFollowRuntime follow,
        FakeSwitcher switcher,
        FakeCameraCommands commands,
        Dictionary<string, IPreviewSource> previews,
        FakeClock? clock = null,
        FakeSafetyStops? safetyStops = null,
        IShotWriter? shotWriter = null) =>
        ScreenFactory.Create(
            switcher,
            commands,
            previews,
            clock: clock ?? new FakeClock(),
            previewsUnavailable: null,
            safetyStops: safetyStops,
            shotWriter: shotWriter,
            follow: follow);

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }

    private static FakeSwitcher Transition(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.InTransition(live, next);
        return switcher;
    }
}
