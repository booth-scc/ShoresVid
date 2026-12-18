using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Closed-loop follow tests. The "world" places the speaker in the Preview through
/// <see cref="PreviewGeometry.PixelsFromCentre"/> — the same rectilinear mapping the controller reads
/// back — so a controller that only works with a linear pixel factor cannot pass.
/// </summary>
public class FramingControllerFollowTests
{
    // ~5.6 deg/s at 60 deg wide: about 1 m/s at 10 m, the walking speed in the research note.
    private const double WalkingDegreesPerSecond = 5.625;

    [Fact]
    public void A_walking_speaker_produces_a_smooth_ramp_not_a_step()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        var rates = new List<double>();
        var positions = new List<double>();

        // Closed loop: the speaker walks in the room at a constant angular speed; where
        // they land in the Preview depends on where the camera has got to.
        var worldPan = 6.0;
        for (var i = 0; i < 30; i++)
        {
            if (i > 0) worldPan += WalkingDegreesPerSecond * 0.1;
            var pixelX = 320 +
                         controller.Geometry.PixelsFromCentre(worldPan - controller.Pose.PanDegrees);
            var command = controller.Step(FollowTestCamera.Standing(pixelX), TimeSpan.FromSeconds(i * 0.1));

            rates.Add(command.PanRateDegreesPerSecond);
            positions.Add(command.PanDegrees);
        }

        var accelerationStep = 12.0 * 0.1; // acceleration limit x tick

        // No step: the command starts at rest, and no tick adds more rate than the
        // acceleration limit allows.
        Assert.Equal(0, rates[0]);
        Assert.True(rates[1] > 0, "the camera should have started moving on the second tick");
        Assert.True(rates[1] <= accelerationStep + 1e-9,
            $"first non-zero rate {rates[1]:0.000} deg/s should be at most one acceleration tick");
        Assert.True(rates[3] < WalkingDegreesPerSecond,
            "the ramp should not have reached walking speed within three ticks");

        for (var i = 1; i < rates.Count; i++)
        {
            Assert.True(rates[i] >= 0, $"pan reversed at tick {i}");
            Assert.True(Math.Abs(rates[i] - rates[i - 1]) <= accelerationStep + 1e-9,
                $"rate stepped by {rates[i] - rates[i - 1]:0.000} deg/s at tick {i}");
        }

        // The camera ends up travelling at the speaker's angular speed, and the pose has
        // moved a sensible distance (not a jump to the target).
        Assert.InRange(rates[^1], WalkingDegreesPerSecond - 0.2, WalkingDegreesPerSecond + 0.2);
        Assert.True(positions[^1] - positions[0] > 10, "the camera should have followed for the walk");
        Assert.True(positions[^1] - positions[0] < 22, "the camera should not have jumped ahead of the walk");

        for (var i = 1; i < positions.Count; i++)
            Assert.True(positions[i] >= positions[i - 1], $"pan went backwards at tick {i}");
    }

    [Fact]
    public void Lead_room_is_signed_toward_travel()
    {
        var rule = FollowTestCamera.Rule() with { LeadRoomFraction = 0.08 };

        var walkingRight = StepAfterWalking(rule, direction: +1);
        var walkingLeft = StepAfterWalking(rule, direction: -1);

        // 8% of 640 px on the side the speaker is heading into: their body is placed left
        // of centre when they walk right, right of centre when they walk left.
        Assert.Equal(320 - 0.08 * 640, walkingRight.DesiredCentreX, 6);
        Assert.Equal(320 + 0.08 * 640, walkingLeft.DesiredCentreX, 6);
        Assert.True(walkingRight.PanRateDegreesPerSecond > 0);
        Assert.True(walkingLeft.PanRateDegreesPerSecond < 0);
    }

    [Fact]
    public void A_standing_speaker_gets_no_lead_room()
    {
        var rule = FollowTestCamera.Rule() with { LeadRoomFraction = 0.08 };
        var controller = new FramingController(rule, FollowTestCamera.Setup(), CameraPose.Origin);
        FramingCommand? command = null;

        // Jitter well inside the dead zone must not read as travel.
        for (var i = 0; i < 10; i++)
        {
            var x = 320 + (i % 2 == 0 ? 2 : -2);
            command = controller.Step(FollowTestCamera.Standing(x), TimeSpan.FromSeconds(i * 0.1));
            Assert.True(Math.Abs(command.DesiredCentreX - 320) < 1e-6,
                $"tick {i}: desired centre {command.DesiredCentreX:0.0} px from jittered x={x}");
        }

        Assert.Equal(320, command!.DesiredCentreX, 6);
        Assert.True(command.InDeadZone);
    }

    [Fact]
    public void Lead_room_follows_the_speaker_not_the_lagging_camera()
    {
        // Once the camera is keeping up, the figure is stationary in the frame
        // (frame velocity ~0) while still walking across the room. Lead room must come
        // from the room velocity, camera pan included, or it vanishes exactly when the
        // follow is working.
        var left = RunClosedLoopWalk(direction: -1);
        var right = RunClosedLoopWalk(direction: +1);

        Assert.True(left.Pose.PanDegrees < -3, "the camera should be panning left");
        Assert.True(right.Pose.PanDegrees > 3, "the camera should be panning right");
        Assert.True(left.Command.DesiredCentreX > 320,
            $"walking left should leave space on the left, wanted {left.Command.DesiredCentreX:0.0} px");
        Assert.True(right.Command.DesiredCentreX < 320,
            $"walking right should leave space on the right, wanted {right.Command.DesiredCentreX:0.0} px");
    }

    [Fact]
    public void A_standing_speaker_outside_the_dead_zone_is_corrected_without_hunting()
    {
        // Steady offset outside the dead zone: the eased response settles on the framing point and
        // the rate decays to the stop threshold rather than oscillating.
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        const double worldPan = 6.0;
        FramingCommand? command = null;
        for (var i = 0; i < 80; i++)
        {
            var pixelX = 320 + controller.Geometry.PixelsFromCentre(worldPan - controller.Pose.PanDegrees);
            command = controller.Step(FollowTestCamera.Standing(pixelX), TimeSpan.FromSeconds(i * 0.1));
        }

        Assert.NotNull(command);
        Assert.True(controller.Pose.PanDegrees > 0, "the camera should have eased toward the target");
        Assert.True(controller.Pose.PanDegrees < worldPan, "the dead zone stops the shot short of centring");
        // The target is brought to the edge of the dead zone; the exact boundary can be a floating
        // rounding step outside, so allow a small epsilon and assert the rate has settled.
        var deadHalfWidth = FollowTestCamera.Rule().DeadZoneWidthFraction * 640 / 2;
        Assert.True(
            Math.Abs(command!.PredictedCentreX - command.DesiredCentreX) <= deadHalfWidth + 1e-3,
            $"the target should be in the dead zone: pred={command.PredictedCentreX:0.000} " +
            $"desired={command.DesiredCentreX:0.000}");
        Assert.True(Math.Abs(command.PanRateDegreesPerSecond) < 0.02,
            $"rate should have settled, was {command.PanRateDegreesPerSecond:0.000}");
        Assert.True(command.PanTiltStop, "a settled target must emit the explicit stop");
    }

    private static (CameraPose Pose, FramingCommand Command) RunClosedLoopWalk(int direction)
    {
        var rule = FollowTestCamera.Rule() with { LeadRoomFraction = 0.08 };
        var controller = new FramingController(rule, FollowTestCamera.Setup(), CameraPose.Origin);
        const double walkSpeed = 6.0;

        var world = -direction * 4.0;
        FramingCommand? command = null;
        for (var i = 0; i < 30; i++)
        {
            world += direction * walkSpeed * 0.1;
            var pixelX = 320 +
                         controller.Geometry.PixelsFromCentre(world - controller.Pose.PanDegrees);
            command = controller.Step(FollowTestCamera.Standing(pixelX), TimeSpan.FromSeconds(i * 0.1));
        }

        return (controller.Pose, command!);
    }

    private static FramingCommand StepAfterWalking(FramingRule rule, int direction)
    {
        var controller = new FramingController(rule, FollowTestCamera.Setup(), CameraPose.Origin);
        FramingCommand? command = null;

        // Five observations 100 ms apart at 6 deg/s give the predictor an exact slope.
        for (var i = 0; i < 5; i++)
        {
            var world = direction * 6.0 * (i * 0.1);
            var x = 320 + controller.Geometry.PixelsFromCentre(world);
            command = controller.Step(FollowTestCamera.Standing(x), TimeSpan.FromSeconds(i * 0.1));
        }

        return command!;
    }
}
