using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class FixedCameraTests
{
    [Fact]
    public void The_Maki_is_a_box_source_and_not_a_Camera()
    {
        var screen = OperatorScreen.CreateDefault();

        var maki = screen.Source("Cam-2S");

        // The GLOSSARY: the Maki is "not a Camera". The type is what makes that impossible to get
        // wrong in the control panel.
        Assert.IsType<BoxCamera>(maki);
        Assert.IsNotType<Camera>(maki);
        Assert.False(maki.CanMove);
        Assert.False(maki.CanFollow);
        Assert.True(maki.IsFixedSource);
        Assert.Empty(maki.Shots);
        Assert.Contains("fixed", maki.PositionText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Staging_the_Maki_shows_an_explanation_and_no_movement_controls()
    {
        var screen = OperatorScreen.CreateDefault();
        var maki = screen.Source("Cam-2S");
        var before = maki.PositionText;

        Assert.Equal(CommandOutcome.Done, screen.Stage(maki));
        Assert.Same(maki, screen.Next);
        Assert.Same(maki, screen.Controlled);

        // The control panel swaps to the explanation: no camera, no shots, and no Live takeover.
        Assert.True(screen.ControlledIsFixed);
        Assert.False(screen.ControlledCanMove);
        Assert.Null(screen.ControlledCamera);
        Assert.Empty(screen.ControlledShots);
        Assert.Equal(before, maki.PositionText);
    }

    [Fact]
    public void Starting_Follow_on_the_Maki_is_impossible_because_it_is_not_a_Camera()
    {
        var screen = OperatorScreen.CreateDefault();

        var maki = screen.Box("Cam-2S");

        Assert.Throws<ArgumentException>(() => screen.Camera("Cam-2S"));
        Assert.False(maki.CanStartFollow);
        Assert.False(maki.IsFollowing);
    }

    [Fact]
    public void Cutting_to_the_Maki_is_allowed_and_it_never_moves()
    {
        var screen = OperatorScreen.CreateDefault();
        var maki = screen.Source("Cam-2S");

        screen.Stage(maki);
        screen.Cut();

        Assert.Same(maki, screen.Live);
        Assert.True(screen.ControlledIsFixed);
    }
}
