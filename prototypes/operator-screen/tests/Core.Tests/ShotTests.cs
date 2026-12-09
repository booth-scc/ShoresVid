using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class ShotTests
{
    [Fact]
    public void Recalling_a_shot_on_Next_moves_that_camera_to_the_shot()
    {
        var screen = OperatorScreen.CreateDefault();
        var onNext = screen.Camera("Cam-3");
        var waist = onNext.Shots.Single(shot => shot.Name == "Waist – centre");

        var outcome = screen.Recall(onNext, waist);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Equal(waist.Position, onNext.Position);
    }

    [Fact]
    public void Recalling_a_shot_on_the_camera_on_Live_asks_first_and_cancel_leaves_it()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var before = onLive.Position;
        var close = onLive.Shots.Single(shot => shot.Size == ShotSize.Close);

        var outcome = screen.Recall(onLive, close);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.Equal(before, onLive.Position);
        Assert.Contains(close.Name, screen.PendingPrompt!.Detail);

        screen.Cancel();

        Assert.Equal(before, onLive.Position);
    }

    [Fact]
    public void Confirming_a_recall_on_the_camera_on_Live_applies_the_shot()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var close = onLive.Shots.Single(shot => shot.Size == ShotSize.Close);
        screen.Recall(onLive, close);

        screen.Confirm();

        Assert.Equal(close.Position, onLive.Position);
    }

    [Fact]
    public void Zooming_the_camera_on_Live_asks_first()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var before = onLive.Position;

        var outcome = screen.Zoom(onLive, delta: 0.05);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.Equal(before, onLive.Position);
        Assert.Contains("zoom Cam-1 in", screen.PendingPrompt!.Detail);
    }

    [Fact]
    public void Zoom_is_clamped_and_reported_on_the_camera_on_Next()
    {
        var screen = OperatorScreen.CreateDefault();
        var onNext = screen.Camera("Cam-3");

        var outcome = screen.Zoom(onNext, delta: 5.0);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Equal(1.0, onNext.Position.Zoom);
        Assert.Contains("100", onNext.PositionText);
    }
}
