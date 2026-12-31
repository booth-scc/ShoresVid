using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// The mount's inversion is a property of the camera frame, so it belongs on the wire: the room-frame
/// tilt demand is flipped when the head is upside down. Before this was wired, an inverted ceiling
/// mount tilted the wrong way with no visible cause.
/// </summary>
public class MountInversionTests
{
    private static (CameraSetup Setup, FramingCommand Command) TiltDownDemand(bool inverted)
    {
        var setup = FollowTestCamera.Setup(inverted: inverted);
        var controller = new FramingController(FollowTestCamera.Rule(), setup, CameraPose.Origin);

        FramingCommand? command = null;

        // A person well below the framing eye line: the controller must tilt down in the room.
        for (var i = 0; i < 5; i++)
        {
            command = controller.Step(
                new TargetObservation(320, TopY: 250, BottomY: 350),
                TimeSpan.FromSeconds(i * 0.1));
        }

        return (setup, command!);
    }

    [Fact]
    public void An_upright_mount_tilts_down_for_a_person_below_the_eye_line()
    {
        var (setup, command) = TiltDownDemand(inverted: false);

        Assert.True(command.TiltRateDegreesPerSecond < 0, "the room-frame demand should be downward");
        Assert.True(setup.ToCameraTiltRate(command.TiltRateDegreesPerSecond) < 0,
            "an upright mount sends the downward demand as a downward wire tilt");
    }

    [Fact]
    public void An_inverted_mount_sends_the_opposite_tilt_direction_for_the_same_demand()
    {
        var (setup, command) = TiltDownDemand(inverted: true);

        Assert.True(command.TiltRateDegreesPerSecond < 0, "the room-frame demand is unchanged");
        Assert.True(setup.ToCameraTiltRate(command.TiltRateDegreesPerSecond) > 0,
            "an inverted mount sends the same room demand as the opposite wire tilt");
    }

    [Fact]
    public void An_inverted_mount_reverses_the_tilt_travel_limits()
    {
        // The calibration has tilt -30...+90 degrees of counts; upside down, the room's range is the
        // same counts read the other way: -90...+30.
        var upright = FollowTestCamera.Setup(inverted: false);
        var inverted = FollowTestCamera.Setup(inverted: true);

        Assert.Equal(-30, upright.TiltMinDegrees, 6);
        Assert.Equal(90, upright.TiltMaxDegrees, 6);
        Assert.Equal(-90, inverted.TiltMinDegrees, 6);
        Assert.Equal(30, inverted.TiltMaxDegrees, 6);
        Assert.Equal(-1, inverted.TiltSign);
    }

    [Fact]
    public void A_measured_command_to_motion_reaches_the_setup()
    {
        var setup = FollowTestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(180));

        Assert.Equal(180, setup.CommandToMotion!.Value.TotalMilliseconds);
        Assert.Null(FollowTestCamera.Setup().CommandToMotion);
    }
}
