using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class ActuationGuardTests
{
    [Fact]
    public void Moving_the_camera_on_Live_does_not_move_it_and_asks_for_confirmation()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var before = onLive.Position;

        var outcome = screen.Nudge(onLive, panDelta: 0.5, tiltDelta: 0);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.Equal(before, onLive.Position);
        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);
        Assert.Equal("Cam-1", prompt.CameraName);
        Assert.Contains("LIVE", prompt.Headline);
        Assert.Contains("pan Cam-1 right", prompt.Detail);
    }

    [Fact]
    public void Cancel_leaves_the_camera_on_Live_untouched()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var before = onLive.Position;
        screen.Nudge(onLive, panDelta: 2.0, tiltDelta: 0);

        screen.Cancel();

        Assert.Null(screen.PendingPrompt);
        Assert.Equal(before, onLive.Position);
        Assert.False(screen.ControlsMoveLiveCamera);
        Assert.Same(screen.Next, screen.Controlled);
    }

    [Fact]
    public void Confirming_applies_the_move_that_was_asked_for()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var before = onLive.Position;
        screen.Nudge(onLive, panDelta: 2.0, tiltDelta: 0);

        screen.Confirm();

        Assert.Null(screen.PendingPrompt);
        Assert.Equal(before.PanDegrees + 2.0, onLive.Position.PanDegrees);
        Assert.True(screen.ControlsMoveLiveCamera);
        Assert.Same(onLive, screen.Controlled);
    }

    [Fact]
    public void Moving_the_camera_on_Next_does_not_ask()
    {
        var screen = OperatorScreen.CreateDefault();
        var onNext = screen.Camera("Cam-3");
        var before = onNext.Position;

        var outcome = screen.Nudge(onNext, panDelta: 2.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Null(screen.PendingPrompt);
        Assert.Equal(before.PanDegrees + 2.0, onNext.Position.PanDegrees);
    }

    [Fact]
    public void Clicking_the_Live_tile_promises_only_the_controls_and_says_nothing_moves_yet()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");

        var outcome = screen.Stage(onLive);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);

        // The tile click arms the controls; it does not move anything by itself.
        Assert.Contains("take the controls", prompt.ActionText);
        Assert.Contains("Cam-1", prompt.Detail);
        Assert.Contains("Nothing moves until", prompt.Detail);
        Assert.Contains("Live picture will move", prompt.Detail);
        Assert.DoesNotContain("on air", prompt.Detail, StringComparison.OrdinalIgnoreCase);

        var before = onLive.Position;
        screen.Confirm();

        Assert.Same(onLive, screen.Controlled);
        Assert.True(screen.ControlsMoveLiveCamera);
        Assert.Equal(before, onLive.Position);
    }
}
