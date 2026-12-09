using ShoresVid.Prototype.OperatorScreen.Core;

namespace ShoresVid.Prototype.OperatorScreen.Core.Tests;

/// <summary>
/// The operating model's interlock (issue #5, ADR 0004): a manual pan/tilt nudge or a shot recall on a
/// following Camera ends its Follow; a manual zoom keeps Follow running and retargets the shot size.
/// </summary>
public class FollowInterlockTests
{
    private static (OperatorScreen Screen, Camera Followed) Following()
    {
        var screen = OperatorScreen.CreateDefault();
        var followed = screen.Camera("Cam-3");
        screen.StartFollow(followed);
        return (screen, followed);
    }

    [Fact]
    public void A_manual_pan_ends_Follow_on_that_camera()
    {
        var (screen, followed) = Following();
        Assert.True(followed.IsFollowing);

        var outcome = screen.Nudge(followed, panDelta: 1.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.False(followed.IsFollowing);
        Assert.Contains("stopped following", screen.Notice);
        Assert.Contains("manual pan", screen.Notice);
    }

    [Fact]
    public void A_manual_tilt_ends_Follow_on_that_camera()
    {
        var (screen, followed) = Following();

        screen.Nudge(followed, panDelta: 0, tiltDelta: 1.0);

        Assert.False(followed.IsFollowing);
    }

    [Fact]
    public void A_manual_zoom_keeps_Follow_running_and_retargets_the_shot_size()
    {
        var (screen, followed) = Following();

        var outcome = screen.Zoom(followed, delta: 0.5);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.True(followed.IsFollowing, "a manual zoom must not take the camera out of Follow");
        Assert.NotNull(followed.FollowShotSize);

        // The seed shots are Wide 0 %, Waist 45 %, Close 80 %; 0.5 is nearest the waist.
        Assert.Equal(ShotSize.Waist, followed.FollowShotSize);
        Assert.Contains("still running", screen.Notice);
        Assert.Contains("waist", screen.Notice);
    }

    [Fact]
    public void A_manual_zoom_on_a_camera_that_is_not_following_changes_nothing_about_Follow()
    {
        var screen = OperatorScreen.CreateDefault();
        var camera = screen.Camera("Cam-3");

        screen.Zoom(camera, delta: 0.5);

        Assert.False(camera.IsFollowing);
        Assert.Null(camera.FollowShotSize);
    }

    [Fact]
    public void Recalling_a_shot_ends_Follow_on_that_camera()
    {
        var (screen, followed) = Following();
        var waist = followed.Shots.Single(shot => shot.Name == "Waist – centre");

        var outcome = screen.Recall(followed, waist);

        Assert.Equal(CommandOutcome.Done, outcome);
        Assert.Equal(waist.Position, followed.Position);
        Assert.False(followed.IsFollowing);
        Assert.Contains("stopped following", screen.Notice);
    }

    [Fact]
    public void The_interlock_applies_only_to_the_camera_that_was_moved()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        var onNext = screen.Camera("Cam-3");

        // Start Follow on both legal slots: one on Live through the guard, one on Next.
        screen.StartFollow(onLive);
        screen.Confirm();
        screen.StartFollow(onNext);
        Assert.True(onLive.IsFollowing);
        Assert.True(onNext.IsFollowing);

        screen.Nudge(onNext, panDelta: 1.0, tiltDelta: 0);

        Assert.False(onNext.IsFollowing);
        Assert.True(onLive.IsFollowing, "moving one camera must not stop another camera's Follow");
    }

    [Fact]
    public void Ending_Follow_on_the_Live_camera_applies_when_the_confirmation_is_accepted()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        screen.StartFollow(onLive);
        screen.Confirm();
        Assert.True(onLive.IsFollowing);

        // The guard asks first, because the camera is on Live; the interlock applies on confirmation.
        var outcome = screen.Nudge(onLive, panDelta: 1.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        Assert.True(onLive.IsFollowing, "nothing has been confirmed yet");

        // The prompt must say what confirming does to Follow, not only that it moves the camera.
        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);
        Assert.Contains("ends its Follow", prompt.Detail);

        screen.Confirm();

        Assert.False(onLive.IsFollowing);
        Assert.Contains("stopped following", screen.Notice);
    }

    [Fact]
    public void The_Live_prompt_for_a_manual_zoom_says_Follow_keeps_running()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        screen.StartFollow(onLive);
        screen.Confirm();

        var outcome = screen.Zoom(onLive, delta: 0.05);

        Assert.Equal(CommandOutcome.NeedsConfirmation, outcome);
        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);
        Assert.Contains("keeps its Follow running", prompt.Detail);
        Assert.Contains("retargets the shot size", prompt.Detail);
    }

    [Fact]
    public void A_Live_camera_that_is_not_following_gets_no_Follow_sentence()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");

        screen.Nudge(onLive, panDelta: 1.0, tiltDelta: 0);

        var prompt = Assert.IsType<ActuationPrompt>(screen.PendingPrompt);
        Assert.DoesNotContain("Follow", prompt.Detail);
    }

    [Fact]
    public void Follow_steering_is_still_exempt_from_the_guard_and_does_not_end_Follow()
    {
        var screen = OperatorScreen.CreateDefault();
        var onLive = screen.Camera("Cam-1");
        screen.StartFollow(onLive);
        screen.Confirm();
        var before = onLive.Position;

        // A running Follow steers the Live camera with no second confirmation and stays running.
        var steering = screen.SteerFollow(onLive, panDelta: 1.0, tiltDelta: 0);

        Assert.Equal(CommandOutcome.Done, steering);
        Assert.Null(screen.PendingPrompt);
        Assert.True(onLive.IsFollowing);
        Assert.Equal(before.PanDegrees + 1.0, onLive.Position.PanDegrees);
    }
}
