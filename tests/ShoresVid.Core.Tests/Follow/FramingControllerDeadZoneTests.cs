using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class FramingControllerDeadZoneTests
{
    [Fact]
    public void A_speaker_inside_the_dead_zone_commands_no_motion_and_the_explicit_stop()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        var initialPan = controller.Pose.PanDegrees;
        var initialTilt = controller.Pose.TiltDegrees;

        for (var i = 0; i < 20; i++)
        {
            // 20 px right of centre: inside the 89.6 px wide, 72 px high dead zone.
            var command = controller.Step(FollowTestCamera.Standing(340), TimeSpan.FromSeconds(i * 0.1));

            Assert.True(command.InDeadZone);
            Assert.False(command.Lost);
            Assert.Equal(0, command.PanRateDegreesPerSecond);
            Assert.Equal(0, command.TiltRateDegreesPerSecond);

            // No motion still means sending the stop: silence leaves the camera moving.
            Assert.True(command.PanTiltStop);
            Assert.Equal(initialPan, command.PanDegrees);
            Assert.Equal(initialTilt, command.TiltDegrees);
        }

        Assert.Equal(initialPan, controller.Pose.PanDegrees);
        Assert.Equal(initialTilt, controller.Pose.TiltDegrees);
    }

    [Fact]
    public void Pose_jitter_inside_the_dead_zone_never_accumulates_into_drift()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        var start = controller.Pose;

        // +/-2 px of pose noise is what RTMPose reports at wide; it must be invisible.
        var offsets = new[] { 2.0, -2.0, 1.0, -1.0, 2.0, -2.0 };
        for (var i = 0; i < 60; i++)
        {
            var x = 320 + offsets[i % offsets.Length];
            controller.Step(FollowTestCamera.Standing(x), TimeSpan.FromSeconds(i * 0.1));
        }

        Assert.Equal(start, controller.Pose);
    }

    [Fact]
    public void Rates_below_the_stop_threshold_request_the_explicit_stop()
    {
        var options = new ControllerOptions { StopThresholdDegreesPerSecond = 0.5 };
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin, options);

        // 1.2 px outside the dead-zone edge: a real but sub-threshold rate.
        controller.Step(FollowTestCamera.Standing(320 + 0.14 * 640 / 2 + 1.2), TimeSpan.Zero);
        var command = controller.Step(
            FollowTestCamera.Standing(320 + 0.14 * 640 / 2 + 1.2), TimeSpan.FromSeconds(0.1));

        Assert.True(command.PanRateDegreesPerSecond > 0);
        Assert.True(command.PanRateDegreesPerSecond < options.StopThresholdDegreesPerSecond);
        Assert.True(command.PanTiltStop);
    }

    [Fact]
    public void Narrowing_the_dead_zone_takes_effect_without_resetting_the_pose()
    {
        var controller = new FramingController(
            FollowTestCamera.Rule(), FollowTestCamera.Setup(), CameraPose.Origin);
        controller.Step(FollowTestCamera.Standing(340), TimeSpan.FromSeconds(0));
        Assert.Equal(0, controller.Pose.PanDegrees);

        // 90 px wide -> 12.8 px wide: the same 20 px offset is now outside the box.
        controller.Retune(FollowTestCamera.Rule() with { DeadZoneWidthFraction = 0.02 });

        var command = controller.Step(FollowTestCamera.Standing(340), TimeSpan.FromSeconds(0.1));
        Assert.True(command.PanRateDegreesPerSecond > 0);
        Assert.True(command.PanDegrees > 0);
        Assert.False(command.InDeadZone);
        Assert.False(command.PanTiltStop);
    }
}
