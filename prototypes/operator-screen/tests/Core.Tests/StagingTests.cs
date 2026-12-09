using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class StagingTests
{
    [Fact]
    public void Staging_another_camera_moves_Next_and_the_controls()
    {
        var screen = OperatorScreen.CreateDefault();
        var cam4 = screen.Camera("Cam-4");

        var outcome = screen.Stage(cam4);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Same(cam4, screen.Next);
        Assert.Same(cam4, screen.Controlled);
        Assert.True(cam4.IsNext);
        Assert.True(cam4.IsControlled);
        Assert.False(screen.ControlsMoveLiveCamera);
    }

    [Fact]
    public void Cutting_puts_Next_on_Live()
    {
        var screen = OperatorScreen.CreateDefault();
        var staged = screen.Next;

        screen.Cut();

        Assert.Same(staged, screen.Live);
        Assert.True(staged.IsLive);
        Assert.False(screen.Camera("Cam-1").IsLive);
        Assert.False(screen.ControlsMoveLiveCamera);
    }

    [Fact]
    public void Clicking_the_camera_on_Live_asks_before_letting_the_controls_move_it()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");

        var outcome = screen.Stage(onLive);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.Same(screen.Next, screen.Controlled);
        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);
        Assert.Equal("Cam-1", prompt.CameraName);
        Assert.Contains("on Live", prompt.Detail);
    }

    [Fact]
    public void Cancelling_a_takeover_of_the_Live_camera_leaves_the_controls_on_Next()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var onNext = screen.Next;
        screen.Stage(onLive);

        screen.Cancel();

        Assert.Same(onNext, screen.Controlled);
        Assert.False(screen.ControlsMoveLiveCamera);
    }

    [Fact]
    public void Confirming_a_takeover_of_the_Live_camera_points_the_controls_at_it()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        screen.Stage(onLive);

        screen.Confirm();

        Assert.Same(onLive, screen.Controlled);
        Assert.True(screen.ControlsMoveLiveCamera);
        Assert.Contains("LIVE", screen.ControlHeading);
    }

    [Fact]
    public void After_a_Cut_moving_the_new_Live_camera_still_asks()
    {
        var screen = OperatorScreen.CreateDefault();
        screen.Cut();
        var onLive = screen.Camera("Cam-3");
        var before = onLive.Position;

        var outcome = screen.Nudge(onLive, panDelta: 2.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.Equal(before, onLive.Position);
    }

    [Fact]
    public void Returning_the_controls_to_Next_disarms_the_Live_camera()
    {
        var screen = OperatorScreen.CreateDefault();
        screen.Stage(screen.Camera("Cam-1"));
        screen.Confirm();

        screen.ReturnControlsToNext();

        Assert.Same(screen.Next, screen.Controlled);
        Assert.False(screen.ControlsMoveLiveCamera);
        Assert.Contains("NEXT", screen.ControlHeading);
    }

    [Fact]
    public void A_tile_tap_stages_the_box_source_and_a_cut_puts_it_on_Live()
    {
        // The window's Tapped handler passes the tile's DataContext, which is a Source: the box tile
        // must behave like any other tile even though it has no controls.
        var screen = OperatorScreen.CreateDefault();
        Source tapped = screen.Source("Cam-2S");

        var outcome = screen.Stage(tapped);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Same(tapped, screen.Next);
        Assert.Same(tapped, screen.Controlled);
        Assert.False(screen.ControlsMoveLiveCamera);

        screen.Cut();

        Assert.Same(tapped, screen.Live);
        Assert.True(tapped.IsLive);
        Assert.Equal("Cam-2S Maki is a fixed box camera · NEXT", screen.ControlHeading);
        Assert.Contains("fixed", screen.Controlled.ControlMarker, StringComparison.OrdinalIgnoreCase);
    }
}
