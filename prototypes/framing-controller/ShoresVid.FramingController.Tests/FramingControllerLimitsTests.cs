using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerLimitsTests
{
    [Fact]
    public void Pan_clamps_at_the_maximum_travel_and_stops_pushing()
    {
        var setup = TestCamera.Setup(panMinDegrees: -10, panMaxDegrees: 10);
        var controller = new FramingController(
            TestCamera.Rule(), setup, new CameraPose(PanDegrees: 9, TiltDegrees: 0, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 40; i++)
        {
            command = controller.Step(TestCamera.Standing(620), TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.PanDegrees <= 10, $"pan {command.PanDegrees} exceeded the limit at tick {i}");
        }

        Assert.Equal(10, command!.PanDegrees, 9);
        Assert.Equal(0, command.PanRateDegreesPerSecond);
        Assert.True(command.Visca.IsStop);
        Assert.Equal("81 01 06 01 03 03 03 03 FF", command.Visca.ToHex());
    }

    [Fact]
    public void Pan_clamps_at_the_minimum_travel_and_stops_pushing()
    {
        var setup = TestCamera.Setup(panMinDegrees: -10, panMaxDegrees: 10);
        var controller = new FramingController(
            TestCamera.Rule(), setup, new CameraPose(PanDegrees: -9, TiltDegrees: 0, ZoomPosition: 0));

        FramingCommand? command = null;
        for (var i = 0; i < 40; i++)
        {
            command = controller.Step(TestCamera.Standing(20), TimeSpan.FromSeconds(i * 0.1));
            Assert.True(command.PanDegrees >= -10, $"pan {command.PanDegrees} crossed the limit at tick {i}");
        }

        Assert.Equal(-10, command!.PanDegrees, 9);
        Assert.Equal(0, command.PanRateDegreesPerSecond);
    }

    [Fact]
    public void Tilt_clamps_at_the_top_of_travel()
    {
        var setup = TestCamera.Setup(tiltMinDegrees: -30, tiltMaxDegrees: 5);
        var controller = new FramingController(
            TestCamera.Rule(), setup, new CameraPose(PanDegrees: 0, TiltDegrees: 4.5, ZoomPosition: 0));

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
    public void The_initial_pose_is_clamped_into_the_mechanical_zoom_range()
    {
        var controller = new FramingController(
            TestCamera.Rule(), TestCamera.Setup(),
            new CameraPose(PanDegrees: 0, TiltDegrees: 0, ZoomPosition: 99999));

        Assert.Equal(16384, controller.Pose.ZoomPosition);
    }
}
