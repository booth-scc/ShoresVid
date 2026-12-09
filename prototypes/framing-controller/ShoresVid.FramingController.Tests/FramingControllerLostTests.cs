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
            Assert.Equal(held, controller.Pose);
        }
    }

    [Fact]
    public void A_lost_target_stops_the_camera_instead_of_leaving_the_last_velocity_running()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);

        // Get the camera genuinely moving first, so the stop is observable.
        FramingCommand? moving = null;
        for (var i = 0; i < 10; i++)
            moving = controller.Step(TestCamera.Standing(320 + 6.0 * i), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(moving);
        Assert.False(moving!.Visca.IsStop);

        var lost = controller.Step(null, TimeSpan.FromSeconds(1.0));

        Assert.True(lost.Lost);
        Assert.Equal("81 01 06 01 03 03 03 03 FF", lost.Visca.ToHex());

        // Zoom is absolute: a hold re-sends the current lens position. The controller starts at
        // position 0, so the datagram is the literal 81 01 04 47 00 00 00 00 FF.
        Assert.Equal("81 01 04 47 00 00 00 00 FF", lost.ViscaZoom.ToHex());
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
