using ShoresVid.FramingController;
using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

/// <summary>
/// Counts only mean an angle once the file's position space and home are applied. The calibration
/// tool writes `positionSpace`, `homePanCounts` and the end-stop counts in that same space, so degrees
/// are <c>(count − home) / countsPerDegree</c>; reading unsigned counts as if zero were the centre
/// leaves half the travel unreachable.
/// </summary>
public class PositionSpaceTests
{
    private const double CountsPerDegree = 192.75;

    private static CameraCalibration Camera(
        string? space,
        int homePan,
        int minPan,
        int maxPan,
        int homeTilt = 0,
        int minTilt = -0x4800,
        int maxTilt = 0x4800)
    {
        return new CameraCalibration(
            Id: "cam-1",
            Model: "BirdDog X4 Ultra",
            Ip: "192.168.10.183",
            Mount: new CameraMount("back left", Inverted: false, homePan, homeTilt)
            {
                PositionSpace = space,
            },
            Pan: new AxisCalibration(CountsPerDegree, minPan, maxPan),
            Tilt: new AxisCalibration(CountsPerDegree, minTilt, maxTilt),
            Zoom: new ZoomCalibration(16384,
            [
                new HfovSample(0, 60),
                new HfovSample(16384, 3.5),
            ])
            {
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(80, 1.7, 60, 1.7),
            Latency: new LatencyCalibration(TimeSpan.FromMilliseconds(180), 2),
            UsesReferenceDefaults: false);
    }

    [Fact]
    public void Unsigned_counts_are_centred_on_0x8000_so_both_halves_of_the_travel_exist()
    {
        var setup = CameraSetup.FromCalibration(
            Camera("unsigned", homePan: 0x8000, minPan: 0x1000, maxPan: 0xF000));

        // (0x1000 − 0x8000) / 192.75 ≈ −148.75°, (0xF000 − 0x8000) / 192.75 ≈ +148.75°.
        Assert.Equal(-148.75, setup.PanMinDegrees, 2);
        Assert.Equal(148.75, setup.PanMaxDegrees, 2);
        Assert.True(setup.PanMinDegrees < -100, "half the travel must not collapse to zero");
        Assert.Equal("unsigned", setup.PositionSpace);
        Assert.Equal(0x8000, setup.HomePanCounts);
    }

    [Fact]
    public void A_signed_camera_is_centred_on_its_measured_home()
    {
        // Home is 500 counts right of the space's zero; travel runs −32767…+32767.
        var setup = CameraSetup.FromCalibration(
            Camera("signed", homePan: 500, minPan: -32767, maxPan: 32767));

        Assert.Equal((-32767 - 500) / CountsPerDegree, setup.PanMinDegrees, 6);
        Assert.Equal((32767 - 500) / CountsPerDegree, setup.PanMaxDegrees, 6);
        Assert.Equal(500, setup.HomePanCounts);
    }

    [Fact]
    public void An_unsigned_camera_can_pan_left_without_being_clamped_at_zero()
    {
        var setup = CameraSetup.FromCalibration(
            Camera("unsigned", homePan: 0x8000, minPan: 0x1000, maxPan: 0xF000));
        var controller = new FramingController(TestCamera.Rule(), setup, CameraPose.Origin);

        // A speaker far to the left of frame: the demand is a left pan, i.e. negative degrees.
        FramingCommand? command = null;
        for (var i = 0; i < 20; i++)
        {
            command = controller.Step(TestCamera.Standing(80), TimeSpan.FromSeconds(i * 0.1));
        }

        Assert.NotNull(command);
        Assert.True(command!.PanDegrees < -0.5,
            $"pan should have moved left from 0, but ended at {command.PanDegrees:0.000}°");
        Assert.Equal(PanDirection.Left, command.Visca.PanDirection);
    }

    [Fact]
    public void Speed_interpolation_follows_the_observed_zoom_direction()
    {
        var wideAtLow = CameraSetup.FromCalibration(Camera("signed", 0, -32767, 32767));
        var wideAtHigh = CameraSetup.FromCalibration(
            Camera("signed", 0, -32767, 32767) with
            {
                Zoom = new ZoomCalibration(16384,
                [
                    new HfovSample(0, 3.5),
                    new HfovSample(16384, 60),
                ])
                { WideEnd = "high" },
            });

        // wide=80 deg/s, tele=1.7 deg/s in the fixture.
        Assert.Equal(80, wideAtLow.MaxPanRateDegPerSecond(0), 6);
        Assert.Equal(1.7, wideAtLow.MaxPanRateDegPerSecond(16384), 6);

        // With the wide end at the high position the curve runs the other way.
        Assert.Equal(80, wideAtHigh.MaxPanRateDegPerSecond(16384), 6);
        Assert.Equal(1.7, wideAtHigh.MaxPanRateDegPerSecond(0), 6);
    }

    [Fact]
    public void An_unknown_position_space_is_not_drivable_and_says_so()
    {
        var camera = Camera(space: null, homePan: 0, minPan: -32767, maxPan: 32767);

        // The setup still draws (centred on zero) so the overlay works, but the camera is refused.
        _ = CameraSetup.FromCalibration(camera);
        Assert.Contains("mount.positionSpace", camera.MissingMeasuredFields);
        Assert.False(camera.CanDrive);
    }

    [Fact]
    public void A_hand_built_camera_is_judged_on_its_values_not_on_an_empty_list()
    {
        // Complete values, never touched by the loader: drivable.
        Assert.True(Camera("unsigned", 0x8000, 0x1000, 0xF000).CanDrive);

        // Missing home: the defaulted zero must not pass as a measured home.
        var noHome = Camera("unsigned", 0, 0x1000, 0xF000) with
        {
            Mount = new CameraMount("back left", Inverted: false, null, null) { PositionSpace = "unsigned" },
        };
        Assert.Contains("mount.homePanCounts", noHome.MissingMeasuredFields);
        Assert.Contains("mount.homeTiltCounts", noHome.MissingMeasuredFields);
        Assert.False(noHome.CanDrive);

        // End stops collapsed or inverted: half the travel would be unusable, so refuse.
        var collapsed = Camera("signed", 0, 0x1000, 0x1000);
        Assert.Contains("pan.travel", collapsed.MissingMeasuredFields);
        Assert.False(collapsed.CanDrive);

        var invertedLimits = Camera("signed", 0, 0x1000, -0x1000);
        Assert.Contains("pan.travel", invertedLimits.MissingMeasuredFields);
        Assert.False(invertedLimits.CanDrive);

        // A zoom maximum outside the vendor's mechanical range is refused too.
        var tooWide = Camera("signed", 0, -32767, 32767) with
        {
            Zoom = Camera("signed", 0, -32767, 32767).Zoom with { MaxPosition = 0xFFFF },
        };
        Assert.Contains("zoom.maxPosition", tooWide.MissingMeasuredFields);
        Assert.False(tooWide.CanDrive);

        // Same hand-built camera, an unobserved zoom direction: not drivable, and the reason names it.
        var unknownDirection = Camera("unsigned", 0x8000, 0x1000, 0xF000) with
        {
            Zoom = new ZoomCalibration(16384, [new HfovSample(0, 60), new HfovSample(16384, 3.5)]),
        };

        Assert.Contains("zoom.wideEnd", unknownDirection.MissingMeasuredFields);
        Assert.False(unknownDirection.CanDrive);

        var zeroCountsPerDegree = Camera("signed", 0, -32767, 32767) with
        {
            Pan = new AxisCalibration(0, -32767, 32767),
        };

        Assert.Contains("pan.countsPerDegree", zeroCountsPerDegree.MissingMeasuredFields);
        Assert.False(zeroCountsPerDegree.CanDrive);
    }
}
