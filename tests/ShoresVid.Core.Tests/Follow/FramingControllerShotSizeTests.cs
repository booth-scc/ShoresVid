using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class FramingControllerShotSizeTests
{
    [Fact]
    public void The_shot_scale_drives_zoom_until_the_person_fills_the_wanted_height()
    {
        var rule = FollowTestCamera.Rule() with { ShotScale = 0.72 };
        var controller = new FramingController(rule, FollowTestCamera.Setup(), CameraPose.Origin);
        const double angularHeightDegrees = 9.4; // ~1.6 m at 10 m

        var zoomPositions = new List<double>();
        var zoomRates = new List<double>();

        for (var i = 0; i < 80; i++)
        {
            var zoomNow = controller.Pose.ZoomPosition;
            var hfovNow = controller.Setup.Lens.HfovAt(zoomNow);
            var heightPixels = angularHeightDegrees / (hfovNow / 640);
            var eye = 0.34 * 360; // exactly the rule's eye line, so tilt has nothing to do

            var command = controller.Step(
                new TargetObservation(320, eye - 0.1 * heightPixels, eye + 0.9 * heightPixels, EyeY: eye),
                TimeSpan.FromSeconds(i * 0.1));
            zoomPositions.Add(command.ZoomPosition);
            zoomRates.Add(command.ZoomPositionsPerSecond);
        }

        var finalHfov = controller.Setup.Lens.HfovAt(controller.Pose.ZoomPosition);
        var finalHeight = angularHeightDegrees / (finalHfov / 640);

        Assert.InRange(finalHeight, 0.72 * 360 - 1, 0.72 * 360 + 1);
        Assert.True(controller.Pose.ZoomPosition > 0, "the camera should have zoomed in from wide");
        Assert.Equal(0, controller.Pose.PanDegrees, 6);
        Assert.Equal(0, controller.Pose.TiltDegrees, 6);

        // Zoom approaches monotonically and settles without hunting (no reversal, no creep).
        for (var i = 1; i < zoomPositions.Count; i++)
            Assert.True(zoomPositions[i] >= zoomPositions[i - 1] - 1e-9,
                $"zoom reversed at tick {i}: {zoomPositions[i - 1]:0.000} -> {zoomPositions[i]:0.000}");
        Assert.True(Math.Abs(zoomRates[^1]) < 0.5,
            $"zoom should have settled, last rate was {zoomRates[^1]:0.000} positions/s");
        Assert.InRange(zoomPositions[^1] - zoomPositions[^5], 0, 0.01);
        Assert.True(controller.Pose.ZoomPosition <= FollowTestCamera.MaxZoomPosition);
    }

    [Fact]
    public void A_person_already_at_the_wanted_size_does_not_move_the_zoom()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);

        FramingCommand? command = null;
        for (var i = 0; i < 20; i++)
            command = controller.Step(FollowTestCamera.Standing(), TimeSpan.FromSeconds(i * 0.1));

        Assert.Equal(0, controller.Pose.ZoomPosition);
        Assert.Equal(0, command!.ZoomPositionsPerSecond);
    }

    [Fact]
    public void Shot_size_zoom_works_when_the_wide_end_is_at_the_high_position()
    {
        var rule = FollowTestCamera.Rule() with { ShotScale = 0.72 };
        var setup = FollowTestCamera.Setup(wideEnd: "high");
        var controller = new FramingController(rule, setup, CameraPose.Origin);
        const double angularHeightDegrees = 9.4;

        for (var i = 0; i < 80; i++)
        {
            var zoomNow = controller.Pose.ZoomPosition;
            var hfovNow = controller.Setup.Lens.HfovAt(zoomNow);
            var heightPixels = angularHeightDegrees / (hfovNow / 640);
            var eye = 0.34 * 360;
            controller.Step(
                new TargetObservation(320, eye - 0.1 * heightPixels, eye + 0.9 * heightPixels, EyeY: eye),
                TimeSpan.FromSeconds(i * 0.1));
        }

        var finalHeight = angularHeightDegrees / (controller.Setup.Lens.HfovAt(controller.Pose.ZoomPosition) / 640);
        Assert.InRange(finalHeight, 0.72 * 360 - 1, 0.72 * 360 + 1);
        Assert.True(controller.Pose.ZoomPosition < FollowTestCamera.MaxZoomPosition,
            "with the wide end high, zooming in moves down from the maximum position");
    }
}
