using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="SteeringConverter.FromFramingCommand"/>. The controller works in degrees per
/// second and absolute zoom counts; the transport takes signed pan/tilt velocity codes (1..24 pan,
/// 1..20 tilt, sign is right/up on the wire) and the absolute zoom position. This conversion is pure
/// and lives in Core beside the controller.
/// </summary>
public class SteeringConverterTests
{
    private static FramingCommand Command(
        double panRate,
        double tiltRate,
        double zoomPosition = 1000,
        bool panTiltStop = false,
        bool inDeadZone = false,
        bool lost = false) =>
        new(
            PanDegrees: 0,
            TiltDegrees: 0,
            ZoomPosition: zoomPosition,
            PanRateDegreesPerSecond: panRate,
            TiltRateDegreesPerSecond: tiltRate,
            ZoomPositionsPerSecond: 0,
            InDeadZone: inDeadZone,
            Lost: lost,
            ObservedCentreX: 320,
            ObservedEyeLineY: 122,
            PredictedCentreX: 320,
            PredictedEyeLineY: 122,
            DesiredCentreX: 320,
            DesiredEyeLineY: 122,
            PanTiltStop: panTiltStop);

    [Fact]
    public void Right_and_up_rates_map_to_positive_velocity_codes_scaled_from_the_wide_speed_range()
    {
        // FollowTestCamera: wide pan 60 deg/s, wide tilt 40 deg/s; codes 1..24 and 1..20.
        var setup = FollowTestCamera.Setup();

        var steering = SteeringConverter.FromFramingCommand(
            Command(panRate: 30, tiltRate: 10, zoomPosition: 0),
            setup);

        Assert.Equal(12, steering.PanVelocity); // 30/60 * 24
        Assert.Equal(5, steering.TiltVelocity); // 10/40 * 20
        Assert.Equal(0, steering.ZoomCounts); // absolute zoom position carried through
    }

    [Fact]
    public void Left_and_down_rates_are_negative_and_an_inverted_mount_flips_the_tilt_code()
    {
        var upright = FollowTestCamera.Setup(inverted: false);
        var inverted = FollowTestCamera.Setup(inverted: true);

        var up = SteeringConverter.FromFramingCommand(Command(panRate: -30, tiltRate: 10, zoomPosition: 0), upright);
        var down = SteeringConverter.FromFramingCommand(Command(panRate: -30, tiltRate: -10, zoomPosition: 0), upright);
        var invertedMount = SteeringConverter.FromFramingCommand(Command(panRate: -30, tiltRate: 10, zoomPosition: 0), inverted);

        Assert.Equal(-12, up.PanVelocity);
        Assert.Equal(5, up.TiltVelocity);
        Assert.Equal(-12, down.PanVelocity);
        Assert.Equal(-5, down.TiltVelocity);
        Assert.Equal(-12, invertedMount.PanVelocity);
        Assert.Equal(-5, invertedMount.TiltVelocity);
    }

    [Fact]
    public void The_speed_range_is_scaled_at_the_current_zoom_position()
    {
        // At tele, FollowTestCamera is pan 6 deg/s and tilt 4 deg/s.
        var setup = FollowTestCamera.Setup();

        var steering = SteeringConverter.FromFramingCommand(
            Command(panRate: 3, tiltRate: 2, zoomPosition: FollowTestCamera.MaxZoomPosition),
            setup);

        Assert.Equal(12, steering.PanVelocity);
        Assert.Equal(10, steering.TiltVelocity);
    }

    [Fact]
    public void Sub_threshold_rates_pan_tilt_stop_and_zero_max_rates_become_the_explicit_stop()
    {
        var setup = FollowTestCamera.Setup();

        var subThreshold = SteeringConverter.FromFramingCommand(
            Command(panRate: 0.01, tiltRate: -0.01),
            setup);
        var stopped = SteeringConverter.FromFramingCommand(
            Command(panRate: 30, tiltRate: 10, panTiltStop: true),
            setup);
        var noSpeed = SteeringConverter.FromFramingCommand(
            Command(panRate: 30, tiltRate: 10),
            setup with
            {
                PanDegPerSecondWide = 0,
                PanDegPerSecondTele = 0,
                TiltDegPerSecondWide = 0,
                TiltDegPerSecondTele = 0,
            });

        Assert.Equal(0, subThreshold.PanVelocity);
        Assert.Equal(0, subThreshold.TiltVelocity);
        Assert.Equal(0, stopped.PanVelocity);
        Assert.Equal(0, stopped.TiltVelocity);
        Assert.Equal(0, noSpeed.PanVelocity);
        Assert.Equal(0, noSpeed.TiltVelocity);
    }

    [Fact]
    public void Zoom_counts_are_rounded_away_from_zero_and_clamped_to_the_calibrated_maximum()
    {
        var setup = FollowTestCamera.Setup();

        Assert.Equal(0, SteeringConverter.FromFramingCommand(Command(0, 0, -20), setup).ZoomCounts);
        Assert.Equal(
            FollowTestCamera.MaxZoomPosition,
            SteeringConverter.FromFramingCommand(Command(0, 0, 99999), setup).ZoomCounts);
        Assert.Equal(2, SteeringConverter.FromFramingCommand(Command(0, 0, 1.5), setup).ZoomCounts);
        Assert.Equal(1235, SteeringConverter.FromFramingCommand(Command(0, 0, 1234.6), setup).ZoomCounts);
    }
}
