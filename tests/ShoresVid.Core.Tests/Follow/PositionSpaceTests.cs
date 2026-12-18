using ShoresVid.Core.Cameras;
using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Counts only mean an angle once the file's position space and home are applied. The calibration
/// tool writes positionSpace, homePanCounts and the end-stop counts in that same space, so degrees are
/// <c>(count - home) / countsPerDegree</c>; reading unsigned counts as if zero were the centre leaves
/// half the travel unreachable.
/// </summary>
public class PositionSpaceTests
{
    private const double CountsPerDegree = 192.75;

    [Fact]
    public void Unsigned_counts_are_centred_on_0x8000_so_both_halves_of_the_travel_exist()
    {
        var setup = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "unsigned",
            homePan: 0x8000,
            minPan: 0x1000,
            maxPan: 0xF000,
            countsPerDegree: CountsPerDegree));

        // (0x1000 - 0x8000) / 192.75 ≈ -148.75°, (0xF000 - 0x8000) / 192.75 ≈ +148.75°.
        Assert.Equal(-148.75, setup.PanMinDegrees, 2);
        Assert.Equal(148.75, setup.PanMaxDegrees, 2);
        Assert.True(setup.PanMinDegrees < -100, "half the travel must not collapse to zero");
        Assert.Equal("unsigned", setup.PositionSpace);
        Assert.Equal(0x8000, setup.HomePanCounts);
    }

    [Fact]
    public void A_signed_camera_is_centred_on_its_measured_home()
    {
        // Home is 500 counts right of the space's zero; travel runs -32767...+32767.
        var setup = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "signed",
            homePan: 500,
            minPan: -32767,
            maxPan: 32767,
            countsPerDegree: CountsPerDegree));

        Assert.Equal((-32767 - 500) / CountsPerDegree, setup.PanMinDegrees, 6);
        Assert.Equal((32767 - 500) / CountsPerDegree, setup.PanMaxDegrees, 6);
        Assert.Equal(500, setup.HomePanCounts);
    }

    [Fact]
    public void An_unsigned_camera_with_a_non_zero_home_pans_both_directions_from_zero()
    {
        var camera = FollowTestCamera.Calibration(
            "unsigned",
            homePan: 0x8000,
            minPan: 0x1000,
            maxPan: 0xF000,
            countsPerDegree: CountsPerDegree);
        var setup = CameraSetup.FromCalibration(camera);

        var leftController = new FramingController(FollowTestCamera.Rule(), setup, CameraPose.Origin);
        FramingCommand? left = null;
        for (var i = 0; i < 20; i++)
            left = leftController.Step(FollowTestCamera.Standing(80), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(left);
        Assert.True(left!.PanDegrees < -0.5,
            $"pan should have moved left from 0, but ended at {left.PanDegrees:0.000}°");
        Assert.True(left.PanRateDegreesPerSecond < 0);

        var rightController = new FramingController(FollowTestCamera.Rule(), setup, CameraPose.Origin);
        FramingCommand? right = null;
        for (var i = 0; i < 20; i++)
            right = rightController.Step(FollowTestCamera.Standing(560), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(right);
        Assert.True(right!.PanDegrees > 0.5,
            $"pan should have moved right from 0, but ended at {right.PanDegrees:0.000}°");
        Assert.True(right.PanRateDegreesPerSecond > 0);
    }

    [Fact]
    public void An_unsigned_camera_with_a_home_away_from_0x8000_reads_degrees_from_that_home()
    {
        // Home 33000 is above the space's nominal centre; the travel 1000..65000 still spans both
        // sides of zero, and panning left from zero is not clamped.
        var setup = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "unsigned",
            homePan: 33000,
            minPan: 1000,
            maxPan: 65000,
            countsPerDegree: CountsPerDegree));

        Assert.Equal(0, setup.PanDegreesFromWireCounts((ushort)33000), 6);
        Assert.True(setup.PanMinDegrees < -100);
        Assert.True(setup.PanMaxDegrees > 100);

        var controller = new FramingController(FollowTestCamera.Rule(), setup, CameraPose.Origin);
        FramingCommand? command = null;
        for (var i = 0; i < 20; i++)
            command = controller.Step(FollowTestCamera.Standing(80), TimeSpan.FromSeconds(i * 0.1));

        Assert.NotNull(command);
        Assert.True(command!.PanDegrees < -0.5,
            $"pan should have moved left from home, but ended at {command.PanDegrees:0.000}°");
    }

    [Fact]
    public void Raw_wire_counts_are_read_in_the_declared_position_space_never_always_signed()
    {
        var signed = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "signed",
            homePan: 0,
            minPan: -32767,
            maxPan: 32767,
            countsPerDegree: 100));
        var unsigned = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "unsigned",
            homePan: 0x8000,
            minPan: 0x1000,
            maxPan: 0xF000,
            countsPerDegree: 100));

        // 0xFC18 is -1000 as signed 16-bit, +64536 as unsigned. The signed camera reads it as -1000
        // counts (-10 degrees); the unsigned camera reads the unsigned value relative to its home
        // 0x8000, so the same wire bits are positive and never read as a signed negative.
        Assert.Equal(-10.0, signed.PanDegreesFromWireCounts(0xFC18), 6);
        Assert.Equal((64536 - 0x8000) / 100.0, unsigned.PanDegreesFromWireCounts(0xFC18), 6);
        Assert.True(unsigned.PanDegreesFromWireCounts(0xFC18) > 0,
            "an unsigned count above 0x8000 must never be read as a negative signed count");

        // Round-trips stay in the declared space.
        var signedWire = signed.PanWireCountsFromDegrees(-10.0);
        Assert.Equal(unchecked((ushort)(short)-1000), signedWire);
        Assert.Equal(-10.0, signed.PanDegreesFromWireCounts(signedWire), 6);

        var unsignedWire = unsigned.PanWireCountsFromDegrees((0xF000 - 0x8000) / 100.0);
        Assert.Equal(0xF000, unsignedWire);
        Assert.Equal((0xF000 - 0x8000) / 100.0, unsigned.PanDegreesFromWireCounts(unsignedWire), 6);
    }

    [Fact]
    public void Pose_from_reported_position_applies_space_home_and_tilt_inversion()
    {
        var setup = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "unsigned",
            homePan: 0x8000,
            minPan: 0x1000,
            maxPan: 0xF000,
            homeTilt: 0x8000,
            minTilt: 0x7000,
            maxTilt: 0x9000,
            inverted: true,
            countsPerDegree: 100));

        // Pan raw 0x83E8 = 33768: +1000 counts from home = +10 deg.
        // Tilt raw 0x81F4: +500 counts from home = +5 deg camera-frame, reversed to -5 deg in the room.
        var pose = setup.PoseFromPosition(new CameraPosition(0x83E8, 0x81F4, 8192));

        Assert.Equal(10.0, pose.PanDegrees, 6);
        Assert.Equal(-5.0, pose.TiltDegrees, 6);
        Assert.Equal(8192, pose.ZoomPosition, 6);
    }

    [Fact]
    public void An_inverted_tilt_reverses_the_limits_and_the_wire_sign()
    {
        var upright = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "signed",
            minTilt: -432,
            maxTilt: 1296,
            countsPerDegree: 14.4));
        var inverted = CameraSetup.FromCalibration(FollowTestCamera.Calibration(
            "signed",
            minTilt: -432,
            maxTilt: 1296,
            inverted: true,
            countsPerDegree: 14.4));

        Assert.Equal(-30, upright.TiltMinDegrees, 6);
        Assert.Equal(90, upright.TiltMaxDegrees, 6);
        Assert.Equal(-90, inverted.TiltMinDegrees, 6);
        Assert.Equal(30, inverted.TiltMaxDegrees, 6);
        Assert.Equal(1, upright.TiltSign);
        Assert.Equal(-1, inverted.TiltSign);

        // The same room-frame downward demand flips sign on the wire when the head is upside down.
        Assert.True(upright.ToCameraTiltRate(-5) < 0);
        Assert.True(inverted.ToCameraTiltRate(-5) > 0);

        // Counts round-trip through the inverted room frame: a room-frame downward angle of -10
        // degrees is +144 counts (wire "up") when the head is upside down.
        Assert.Equal(-10, inverted.TiltDegreesFromCounts(144), 6);
        Assert.Equal(144, inverted.TiltCountsFromDegrees(-10), 6);
        Assert.Equal(144, inverted.TiltWireCountsFromDegrees(-10));
        Assert.Equal(-10, inverted.TiltDegreesFromWireCounts(144), 6);
    }

    [Fact]
    public void Speed_interpolation_follows_the_observed_zoom_direction()
    {
        var wideAtLow = CameraSetup.FromCalibration(FollowTestCamera.Calibration(wideAtHigh: false));
        var wideAtHigh = CameraSetup.FromCalibration(FollowTestCamera.Calibration(wideAtHigh: true));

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
        var camera = FollowTestCamera.Calibration(space: null);

        Assert.Contains("mount.positionSpace", camera.MissingMeasuredFields);
        Assert.False(camera.CanDrive);
        Assert.False(CameraSetup.TryFromCalibration(camera, out var setup, out var refusal));
        Assert.Null(setup);
        Assert.Contains("mount.positionSpace", refusal);
        Assert.Throws<InvalidOperationException>(() => PositionCounts.FromWire(1, null));
        Assert.Throws<InvalidOperationException>(() => PositionCounts.ToWire(1, null));
    }
}
