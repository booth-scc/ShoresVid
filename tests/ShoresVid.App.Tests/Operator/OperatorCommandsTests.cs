using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// Camera commands: they go through the guard's port, a Live move raises the guard's confirmation,
/// Cancel is a no-op, and a disabled panel never reaches the port at all.
/// </summary>
public class OperatorCommandsTests
{
    [Fact]
    public async Task A_nudge_on_the_next_camera_goes_through_the_guard_and_reports_its_sentence()
    {
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();

        Assert.Equal(["nudge cam-3 120 0"], commands.Calls);
        Assert.True(screen.HasNotice);
        Assert.Contains("Applied", screen.NoticeText);
        Assert.Null(screen.PendingConfirmation);
    }

    [Fact]
    public async Task A_shot_recall_goes_through_the_guard_with_the_shot_id()
    {
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        await screen.RecallAsync("cam-3-waist");

        Assert.Equal(["recall cam-3 cam-3-waist"], commands.Calls);
        Assert.Contains("Applied", screen.NoticeText);
    }

    [Fact]
    public async Task A_move_on_the_live_camera_raises_the_guards_confirmation_verbatim()
    {
        var switcher = Stable(1, 3);
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var clock = new FakeClock();
        commands.Confirmation = new ConfirmationRequest(
            "token-live",
            TestConfig.Cam3,
            CameraCommand.Nudge(120, 0),
            "CAM-3 IS ON LIVE",
            "The Live picture will move while you do it.",
            "Yes — move the Live picture",
            "Cancel — leave the camera alone",
            clock.Now.AddSeconds(5));

        var screen = ScreenFactory.Create(switcher, commands, ScreenFactory.HealthyPreviews(), clock: clock);

        await screen.PanPositiveAsync();

        Assert.True(screen.HasPendingConfirmation);
        var pending = screen.PendingConfirmation!;
        Assert.Equal("CAM-3 IS ON LIVE", pending.Headline);
        Assert.Equal("The Live picture will move while you do it.", pending.Detail);
        Assert.Equal("Yes — move the Live picture", pending.ConfirmText);
        Assert.Equal("Cancel — leave the camera alone", pending.CancelText);
        Assert.Equal("token-live", pending.Token);
        Assert.Equal(CameraCommand.Nudge(120, 0), pending.Command);
        Assert.Empty(commands.ConfirmedTokens);
    }

    [Fact]
    public async Task Cancelling_the_confirmation_sends_no_command_and_promises_nothing_moved()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();
        var token = screen.PendingConfirmation!.Token;

        screen.Cancel();

        Assert.False(screen.HasPendingConfirmation);
        Assert.Empty(commands.ConfirmedTokens);
        Assert.Equal([token], commands.CancelledTokens);
        Assert.Contains("nothing moved", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Confirming_applies_exactly_the_command_that_was_named()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        commands.ConfirmOutcome = new CommandOutcome.Applied(
            "Applied: nudge Cam-3 (pan +120 counts).",
            []);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();
        var pending = screen.PendingConfirmation!;
        await screen.ConfirmAsync();

        Assert.Equal([pending.Token], commands.ConfirmedTokens);
        Assert.False(screen.HasPendingConfirmation);
        Assert.Equal("Applied: nudge Cam-3 (pan +120 counts).", screen.NoticeText);
    }

    [Fact]
    public async Task An_expired_confirmation_clears_itself_and_moves_nothing()
    {
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        commands.Confirmation = new ConfirmationRequest(
            "token-expiring",
            TestConfig.Cam3,
            CameraCommand.Zoom(80),
            "CAM-3 IS ON LIVE",
            "The Live picture will change zoom.",
            "Yes",
            "Cancel",
            clock.Now.AddSeconds(5));
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock);

        await screen.ZoomPositiveAsync();
        Assert.True(screen.HasPendingConfirmation);

        clock.Advance(TimeSpan.FromSeconds(6));
        screen.Refresh();

        Assert.False(screen.HasPendingConfirmation);
        Assert.Empty(commands.ConfirmedTokens);
        Assert.Contains("expired", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nothing moved", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task During_a_transition_the_incoming_camera_still_asks_for_confirmation()
    {
        var switcher = new FakeSwitcher();
        switcher.InTransition(live: 1, next: 3);
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var screen = ScreenFactory.Create(
            switcher,
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();

        Assert.True(screen.HasPendingConfirmation);
        Assert.Contains("both", screen.Controls.RoleText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FailureKind.SwitcherTransition, screen.Banner!.Kind);
    }

    [Fact]
    public async Task After_a_cut_the_controls_follow_the_new_Next_and_never_command_the_camera_that_just_went_Live()
    {
        // A cut swaps program and preview: Cam-3 is Live, Cam-1 is the new Next. The controls bind
        // to Next, so a nudge moves Cam-1 and never the Camera that just went Live.
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(Stable(live: 3, next: 1), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();

        Assert.Equal(["nudge cam-1 120 0"], commands.Calls);
        Assert.DoesNotContain(commands.Calls, call => call.Contains("cam-3", StringComparison.Ordinal));
        Assert.Contains("Cam-1", screen.Controls.Heading);
        Assert.Contains("NEXT", screen.Controls.Heading);
    }

    [Fact]
    public async Task When_Next_and_Live_are_the_same_camera_a_move_asks_the_guard()
    {
        // The ATEM's preview is set to the program input, so the target is both Next and Live.
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var screen = ScreenFactory.Create(Stable(live: 3, next: 3), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();

        Assert.True(screen.HasPendingConfirmation);
        Assert.Equal("LIVE", screen.Controls.RoleText);
        // The fake records the one call that reached the guard; the guard answered with its
        // confirmation, so nothing was confirmed and no camera was commanded.
        Assert.Equal(["nudge cam-3 120 0"], commands.Calls);
        Assert.Empty(commands.ConfirmedTokens);
    }

    [Fact]
    public async Task An_offline_camera_never_reaches_the_command_port()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(400, 500, 600));
        var screen = ScreenFactory.Create(Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();
        await screen.ZoomPositiveAsync();
        await screen.RecallAsync("cam-3-waist");

        Assert.Empty(commands.Calls);
        Assert.Contains("offline", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_fixed_source_never_reaches_the_command_port()
    {
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(Stable(1, 2), commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();
        await screen.RecallAsync("cam-3-waist");

        Assert.Empty(commands.Calls);
        Assert.True(screen.Controls.IsFixedSource);
    }

    [Fact]
    public async Task A_refusal_is_shown_as_the_guards_reason()
    {
        var switcher = Stable(1, 3);
        var commands = TestConfig.OnlineCommands();
        commands.Refusal = _ => "Refused: Cam-3 is not on Next. Nothing was sent.";
        var screen = ScreenFactory.Create(switcher, commands, ScreenFactory.HealthyPreviews());

        await screen.PanPositiveAsync();

        Assert.Equal("Refused: Cam-3 is not on Next. Nothing was sent.", screen.NoticeText);
        Assert.Null(screen.PendingConfirmation);
    }

    [Fact]
    public async Task Pressing_another_control_while_a_confirmation_is_open_says_so()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: new FakeClock());

        await screen.PanPositiveAsync();
        Assert.True(screen.HasPendingConfirmation);
        var calls = commands.Calls.Count;

        await screen.ZoomPositiveAsync();

        Assert.Equal(calls, commands.Calls.Count);
        Assert.Equal(OperatorScreenViewModel.ConfirmationOpenNotice, screen.NoticeText);
        Assert.True(screen.HasPendingConfirmation);
    }

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }
}
