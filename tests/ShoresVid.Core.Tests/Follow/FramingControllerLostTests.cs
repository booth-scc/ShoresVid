using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class FramingControllerLostTests
{
    [Fact]
    public void A_lost_target_holds_the_shot_still_with_no_hunting()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);

        // Walk for a second so the camera is moving and the predictor has a velocity.
        for (var i = 0; i < 10; i++)
            controller.Step(FollowTestCamera.Standing(320 + 6.0 * i), TimeSpan.FromSeconds(i * 0.1));

        var held = controller.Pose;

        for (var i = 10; i < 30; i++)
        {
            var command = controller.Step(null, TimeSpan.FromSeconds(i * 0.1));

            Assert.True(command.Lost);
            Assert.Equal(0, command.PanRateDegreesPerSecond);
            Assert.Equal(0, command.TiltRateDegreesPerSecond);
            Assert.Equal(0, command.ZoomPositionsPerSecond);
            Assert.True(command.PanTiltStop);
            Assert.Equal(held, controller.Pose);
            Assert.Equal(held.ZoomPosition, command.ZoomPosition);
        }
    }

    [Fact]
    public void A_lost_target_stops_the_camera_instead_of_leaving_the_last_velocity_running()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);

        // Get the camera genuinely moving first, so the stop is observable.
        FramingCommand? moving = null;
        for (var i = 0; i < 10; i++)
            moving = controller.Step(FollowTestCamera.Standing(320 + 6.0 * i), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(moving);
        Assert.False(moving!.PanTiltStop);

        var lost = controller.Step(null, TimeSpan.FromSeconds(1.0));

        Assert.True(lost.Lost);
        Assert.True(lost.PanTiltStop);
        Assert.Equal(0, lost.PanRateDegreesPerSecond);
        Assert.Equal(0, lost.TiltRateDegreesPerSecond);
    }

    [Fact]
    public void A_lost_target_does_not_creep_even_if_the_rule_is_tuned_between_ticks()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        controller.Step(FollowTestCamera.Standing(500), TimeSpan.FromSeconds(0));
        var heldPan = controller.Pose.PanDegrees;

        for (var i = 1; i < 10; i++)
            controller.Step(null, TimeSpan.FromSeconds(i * 0.1));

        Assert.Equal(heldPan, controller.Pose.PanDegrees);
        Assert.Equal(0, controller.Pose.TiltDegrees);
    }

    [Fact]
    public void A_lost_target_forgets_the_velocity_estimate_so_reacquisition_cannot_jump()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);

        FramingCommand? moving = null;
        for (var i = 0; i < 10; i++)
            moving = controller.Step(FollowTestCamera.Standing(320 + 6.0 * i), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(moving);
        Assert.True(moving!.PredictedCentreX > moving.ObservedCentreX + 1,
            "the moving target should have been predicted ahead of its observed column");

        // The person is Lost for several ticks, then reappears at the same column. The old velocity
        // must not carry across: the prediction starts from the new observation, not ahead of it.
        for (var i = 10; i < 15; i++)
            controller.Step(null, TimeSpan.FromSeconds(i * 0.1));

        var reacquired = controller.Step(
            FollowTestCamera.Standing(400), TimeSpan.FromSeconds(1.5));

        Assert.False(reacquired.Lost);
        Assert.Equal(400, reacquired.ObservedCentreX, 6);
        Assert.Equal(400, reacquired.PredictedCentreX, 6);
        Assert.Equal(320, reacquired.DesiredCentreX, 6);
    }
}
