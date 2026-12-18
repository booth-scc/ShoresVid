using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class FramingControllerLimitsTests
{
    [Fact]
    public void Pan_clamps_at_the_maximum_travel_and_stops_pushing()
    {
        var setup = FollowTestCamera.Setup(panMinDegrees: -10, panMaxDegrees: 10);
        var controller = new FramingController(
            FollowTestCamera.Rule(), setup,
            new CameraPose(PanDegrees: 9, TiltDegrees: 0, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 40; i++)
        {
            command = controller.Step(FollowTestCamera.Standing(620), TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.PanDegrees <= 10, $"pan {command.PanDegrees} exceeded the limit at tick {i}");
        }

        Assert.Equal(10, command!.PanDegrees, 9);
        Assert.Equal(0, command.PanRateDegreesPerSecond);
        Assert.True(command.PanTiltStop);
    }

    [Fact]
    public void Pan_clamps_at_the_minimum_travel_and_stops_pushing()
    {
        var setup = FollowTestCamera.Setup(panMinDegrees: -10, panMaxDegrees: 10);
        var controller = new FramingController(
            FollowTestCamera.Rule(), setup,
            new CameraPose(PanDegrees: -9, TiltDegrees: 0, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 40; i++)
        {
            command = controller.Step(FollowTestCamera.Standing(20), TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.PanDegrees >= -10, $"pan {command.PanDegrees} crossed the limit at tick {i}");
        }

        Assert.Equal(-10, command!.PanDegrees, 9);
        Assert.Equal(0, command.PanRateDegreesPerSecond);
        Assert.True(command.PanTiltStop);
    }

    [Fact]
    public void Tilt_clamps_at_the_top_of_travel()
    {
        var setup = FollowTestCamera.Setup(tiltMinDegrees: -30, tiltMaxDegrees: 5);
        var controller = new FramingController(
            FollowTestCamera.Rule(), setup,
            new CameraPose(PanDegrees: 0, TiltDegrees: 4.5, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 40; i++)
        {
            // Eyes far above the wanted line: wants a big upward tilt.
            command = controller.Step(
                new TargetObservation(320, TopY: -100, BottomY: 0),
                TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.TiltDegrees <= 5, $"tilt {command.TiltDegrees} exceeded the limit at tick {i}");
        }

        Assert.Equal(5, command!.TiltDegrees, 9);
        Assert.Equal(0, command.TiltRateDegreesPerSecond);
    }

    [Fact]
    public void An_inverted_mount_clamps_at_the_reversed_top_of_travel()
    {
        var setup = FollowTestCamera.Setup(tiltMinDegrees: -30, tiltMaxDegrees: 90, inverted: true);
        var controller = new FramingController(
            FollowTestCamera.Rule(), setup,
            new CameraPose(PanDegrees: 0, TiltDegrees: 25, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 80; i++)
        {
            // A person low in frame wants a downward room tilt; upside down the room range tops at +30.
            command = controller.Step(
                new TargetObservation(320, TopY: 250, BottomY: 350),
                TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.TiltDegrees >= -90 && command.TiltDegrees <= 30,
                $"tilt {command.TiltDegrees} left the inverted travel at tick {i}");
        }

        Assert.Equal(-90, command!.TiltDegrees, 9);
        Assert.Equal(0, command.TiltRateDegreesPerSecond);
        Assert.True(setup.ToCameraTiltRate(command.TiltRateDegreesPerSecond) == 0);
    }

    [Fact]
    public void The_initial_pose_is_clamped_into_the_mechanical_zoom_range()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(),
            new CameraPose(PanDegrees: 0, TiltDegrees: 0, ZoomPosition: 99999));

        Assert.Equal(16384, controller.Pose.ZoomPosition);
    }
}
