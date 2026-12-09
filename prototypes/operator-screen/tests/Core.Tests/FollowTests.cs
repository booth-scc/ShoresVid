using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

public class FollowTests
{
    [Fact]
    public void Follow_starts_on_the_camera_on_Next()
    {
        var screen = OperatorScreen.CreateDefault();
        var onNext = screen.Camera("Cam-3");

        var outcome = screen.StartFollow(onNext);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.True(onNext.IsFollowing);
    }

    [Fact]
    public void Follow_survives_its_camera_going_Live()
    {
        var screen = OperatorScreen.CreateDefault();
        var followed = screen.Camera("Cam-3");
        screen.StartFollow(followed);

        screen.Cut();

        Assert.Same(followed, screen.Live);
        Assert.True(followed.IsFollowing);
    }

    [Fact]
    public void Follow_steers_the_camera_on_Live_without_asking_but_the_volunteers_hand_still_does()
    {
        var screen = OperatorScreen.CreateDefault();
        var followed = screen.Camera("Cam-3");
        screen.StartFollow(followed);
        screen.Cut();
        var before = followed.Position;

        var steering = screen.SteerFollow(followed, panDelta: 1.0, tiltDelta: 0);
        var manual = screen.Nudge(followed, panDelta: 1.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.Done, steering);
        Assert.Equal(before.PanDegrees + 1.0, followed.Position.PanDegrees);
        Assert.Equal(CommandOutcome.NeedsConfirmation, manual);
        Assert.Equal(before.PanDegrees + 1.0, followed.Position.PanDegrees);
    }

    [Fact]
    public void Follow_stops_when_its_camera_is_replaced_on_Next_and_is_not_on_Live()
    {
        var screen = OperatorScreen.CreateDefault();
        var followed = screen.Camera("Cam-4");
        screen.Stage(followed);
        screen.StartFollow(followed);
        Assert.True(followed.IsFollowing);

        screen.Stage(screen.Camera("Cam-3"));

        Assert.False(followed.IsFollowing);
    }

    [Fact]
    public void Follow_stops_when_the_camera_it_followed_goes_off_air()
    {
        var screen = OperatorScreen.CreateDefault();
        var followed = screen.Camera("Cam-3");
        screen.StartFollow(followed);
        screen.Cut();
        screen.Stage(screen.Camera("Cam-4"));
        screen.Cut();
        Assert.Same(screen.Camera("Cam-4"), screen.Live);

        Assert.False(followed.IsFollowing);
    }

    [Fact]
    public void Starting_Follow_on_the_camera_on_Live_asks_first_and_does_not_arm_manual_moves()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");

        var outcome = screen.StartFollow(onLive);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.False(onLive.IsFollowing);

        screen.Confirm();

        Assert.True(onLive.IsFollowing);
        Assert.False(screen.ControlsMoveLiveCamera);
        Assert.Same(screen.Next, screen.Controlled);
        Assert.Equal(CommandOutcome.NeedsConfirmation, screen.Nudge(onLive, 1.0, 0));
    }

    [Fact]
    public void Follow_cannot_start_on_a_camera_that_is_neither_Next_nor_Live()
    {
        var screen = OperatorScreen.CreateDefault();
        var idle = screen.Camera("Cam-4");

        var outcome = screen.StartFollow(idle);

        Assert.Equal(CommandOutcome.Blocked, outcome);
        Assert.False(idle.IsFollowing);
    }

    [Fact]
    public void Stopping_Follow_on_the_camera_on_Live_does_not_ask()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        screen.StartFollow(onLive);
        screen.Confirm();

        screen.StopFollow(onLive);

        Assert.False(onLive.IsFollowing);
        Assert.Null(screen.PendingPrompt);
    }
}
