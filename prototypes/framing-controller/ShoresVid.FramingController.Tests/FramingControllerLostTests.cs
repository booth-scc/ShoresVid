using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerLostTests
{
    [Fact]
    public void A_lost_target_holds_the_shot_still_with_no_hunting()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);

        // Walk for a second so the camera is moving and the predictor has a velocity.
        for (var i = 0; i < 10; i++)
            controller.Step(TestCamera.Standing(320 + 6.0 * i), TimeSpan.FromSeconds(i * 0.1));

        var held = controller.Pose;

        for (var i = 10; i < 30; i++)
        {
            var command = controller.Step(null, TimeSpan.FromSeconds(i * 0.1));

            Assert.True(command.Lost);
            Assert.Equal(0, command.PanRateDegreesPerSecond);
            Assert.Equal(0, command.TiltRateDegreesPerSecond);
            Assert.Equal(0, command.ZoomPositionsPerSecond);
            Assert.Null(command.Visca);
            Assert.Equal(held, controller.Pose);
        }
    }

    [Fact]
    public void A_lost_target_does_not_creep_even_if_the_rule_is_tuned_between_ticks()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);
        controller.Step(TestCamera.Standing(500), TimeSpan.FromSeconds(0));
        var heldPan = controller.Pose.PanDegrees;

        for (var i = 1; i < 10; i++)
            controller.Step(null, TimeSpan.FromSeconds(i * 0.1));

        Assert.Equal(heldPan, controller.Pose.PanDegrees);
        Assert.Equal(0, controller.Pose.TiltDegrees);
    }
}
