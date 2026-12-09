using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerShotSizeTests
{
    [Fact]
    public void The_shot_scale_drives_zoom_until_the_person_fills_the_wanted_height()
    {
        var rule = TestCamera.Rule() with { ShotScale = 0.72 };
        var controller = new FramingController(rule, TestCamera.Setup(), CameraPose.Origin);
        const double angularHeightDegrees = 9.4; // ~1.6 m at 10 m

        for (var i = 0; i < 50; i++)
        {
            var zoomNow = controller.Pose.ZoomPosition;
            var hfovNow = controller.Setup.Lens.HfovAt(zoomNow);
            var heightPixels = angularHeightDegrees / (hfovNow / 640);
            var eye = 0.34 * 360; // exactly the rule's eye line, so tilt has nothing to do

            controller.Step(
                new TargetObservation(320, eye - 0.1 * heightPixels, eye + 0.9 * heightPixels, EyeY: eye),
                TimeSpan.FromSeconds(i * 0.1));
        }

        var finalHfov = controller.Setup.Lens.HfovAt(controller.Pose.ZoomPosition);
        var finalHeight = angularHeightDegrees / (finalHfov / 640);

        Assert.Equal(0.72 * 360, finalHeight, 0); // within 1 px of the 72% waist shot
        Assert.True(controller.Pose.ZoomPosition > 0, "the camera should have zoomed in from wide");
        Assert.Equal(0, controller.Pose.PanDegrees, 6);
        Assert.Equal(0, controller.Pose.TiltDegrees, 6);
    }

    [Fact]
    public void A_person_already_at_the_wanted_size_does_not_move_the_zoom()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);

        for (var i = 0; i < 20; i++)
            controller.Step(TestCamera.Standing(), TimeSpan.FromSeconds(i * 0.1));

        Assert.Equal(0, controller.Pose.ZoomPosition);
    }
}
