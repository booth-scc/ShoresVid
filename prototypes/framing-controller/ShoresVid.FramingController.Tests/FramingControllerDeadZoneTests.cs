using ShoresVid.FramingController;
using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

/// <summary>
/// The camera the prototype runs on until ticket #7 calibrates the BirdDogs: the
/// reference app's PTZOptics numbers, exposed so each test can vary one axis.
/// </summary>
internal static class TestCamera
{
    public static CameraSetup Setup(
        double panMinDegrees = -170,
        double panMaxDegrees = 170,
        double tiltMinDegrees = -30,
        double tiltMaxDegrees = 90,
        bool inverted = false,
        TimeSpan? commandToMotion = null)
    {
        var reference = CalibrationSet.ReferenceCamera;
        var pan = reference.Pan with
        {
            MinCounts = panMinDegrees * reference.Pan.CountsPerDegree,
            MaxCounts = panMaxDegrees * reference.Pan.CountsPerDegree,
        };
        var tilt = reference.Tilt with
        {
            MinCounts = tiltMinDegrees * reference.Tilt.CountsPerDegree,
            MaxCounts = tiltMaxDegrees * reference.Tilt.CountsPerDegree,
        };
        return CameraSetup.FromCalibration(reference with
        {
            Pan = pan,
            Tilt = tilt,
            Mount = reference.Mount with { Inverted = inverted },
            Latency = new LatencyCalibration(commandToMotion, 0),
        });
    }

    /// <summary>
    /// The standard rule for controller tests: a 100 px person is exactly the wanted
    /// shot size, so the zoom loop is at rest and the pan/tilt behaviour is isolated.
    /// </summary>
    public static FramingRule Rule() => FramingRule.Default with
    {
        ShotScale = 100.0 / PreviewGeometry.DefaultHeight,
        LeadRoomFraction = 0,
        DeadZoneWidthFraction = 0.14,
        DeadZoneHeightFraction = 0.20,
        EasingRatePerSecond = 3.0,
    };

    public static ControllerOptions Options(TimeSpan? predictionHorizon = null) => new()
    {
        PredictionHorizon = predictionHorizon,
    };

    /// <summary>A standing adult at 10 m: ~100 px tall and ~35 px wide on the 640x360 proxy.</summary>
    public static TargetObservation Standing(double centreX = 320) =>
        new(centreX, TopY: 110, BottomY: 210);
}

public class FramingControllerDeadZoneTests
{
    [Fact]
    public void A_speaker_inside_the_dead_zone_commands_no_motion()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);
        var initialPan = controller.Pose.PanDegrees;
        var initialTilt = controller.Pose.TiltDegrees;

        for (var i = 0; i < 20; i++)
        {
            // 20 px right of centre: inside the 89.6 px wide, 72 px high dead zone.
            var command = controller.Step(TestCamera.Standing(340), TimeSpan.FromSeconds(i * 0.1));

            Assert.True(command.InDeadZone);
            Assert.False(command.Lost);
            Assert.Equal(0, command.PanRateDegreesPerSecond);
            Assert.Equal(0, command.TiltRateDegreesPerSecond);

            // No motion still means sending the stop: silence leaves the camera moving.
            Assert.True(command.Visca.IsStop);
            Assert.Equal("81 01 06 01 03 03 03 03 FF", command.Visca.ToHex());

            // Zoom is absolute, so "no zoom motion" is the current lens position. These fixtures start
            // at zoom 0, so the datagram is the literal 81 01 04 47 00 00 00 00 FF.
            Assert.Equal("81 01 04 47 00 00 00 00 FF", command.ViscaZoom.ToHex());
        }

        Assert.Equal(initialPan, controller.Pose.PanDegrees);
        Assert.Equal(initialTilt, controller.Pose.TiltDegrees);
    }

    [Fact]
    public void Pose_jitter_inside_the_dead_zone_never_accumulates_into_drift()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);
        var start = controller.Pose;

        // +/-2 px of pose noise is what RTMPose reports at wide; it must be invisible.
        var offsets = new[] { 2.0, -2.0, 1.0, -1.0, 2.0, -2.0 };
        for (var i = 0; i < 60; i++)
        {
            var x = 320 + offsets[i % offsets.Length];
            controller.Step(TestCamera.Standing(x), TimeSpan.FromSeconds(i * 0.1));
        }

        Assert.Equal(start, controller.Pose);
    }

    [Fact]
    public void Narrowing_the_dead_zone_takes_effect_without_resetting_the_pose()
    {
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);
        controller.Step(TestCamera.Standing(340), TimeSpan.FromSeconds(0));
        Assert.Equal(0, controller.Pose.PanDegrees);

        // 90 px wide -> 12.8 px wide: the same 20 px offset is now outside the box.
        controller.Retune(TestCamera.Rule() with { DeadZoneWidthFraction = 0.02 });

        var command = controller.Step(TestCamera.Standing(340), TimeSpan.FromSeconds(0.1));
        Assert.True(command.PanRateDegreesPerSecond > 0);
        Assert.True(command.PanDegrees > 0);
    }
}
