using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class FixedCameraTests
{
    [Fact]
    public void The_Maki_tile_offers_no_movement_controls()
    {
        var screen = OperatorScreen.CreateDefault();
        var maki = screen.Camera("Cam-2S");

        Assert.False(maki.CanMove);
        Assert.False(maki.CanFollow);
        Assert.Empty(maki.Shots);
        Assert.Equal(CommandOutcome.Blocked, screen.Nudge(maki, panDelta: 2.0, tiltDelta: 0));
        Assert.Equal(CommandOutcome.Blocked, screen.Zoom(maki, delta: 0.05));
        Assert.Null(screen.PendingPrompt);
    }

    [Fact]
    public void The_Maki_can_be_staged_and_cut_to_but_never_moves()
    {
        var screen = OperatorScreen.CreateDefault();
        var maki = screen.Camera("Cam-2S");
        var before = maki.Position;

        Assert.Equal(CommandOutcome.Done, screen.Stage(maki));
        Assert.Same(maki, screen.Next);
        Assert.Same(maki, screen.Controlled);

        screen.Stage(maki);
        screen.Nudge(maki, panDelta: 2.0, tiltDelta: 0);
        screen.Zoom(maki, delta: 0.05);

        Assert.Equal(before, maki.Position);
        Assert.Contains("fixed", screen.Notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Starting_Follow_on_the_Maki_is_blocked()
    {
        var screen = OperatorScreen.CreateDefault();
        var maki = screen.Camera("Cam-2S");
        screen.Stage(maki);

        var outcome = screen.StartFollow(maki);

        Assert.Equal(CommandOutcome.Blocked, outcome);
        Assert.False(maki.IsFollowing);
        Assert.Contains("cannot follow", screen.Notice);
    }
}
