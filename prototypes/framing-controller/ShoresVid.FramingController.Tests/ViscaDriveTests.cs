using ShoresVid.FramingController;
using ShoresVid.FramingController.Calibration;
using ShoresVid.FramingController.Drive;

namespace ShoresVid.FramingController.Tests;

/// <summary>
/// The guarded drive path. Every test uses <see cref="RecordingViscaSink"/>: no socket is opened and
/// no datagram leaves the process. Nothing here proves a camera would obey these bytes.
/// </summary>
public class ViscaDriveTests
{
    private static CameraCalibration MeasuredCamera(
        bool inverted = false,
        string? ip = "192.168.10.183") =>
        CalibrationSet.ReferenceCamera with
        {
            Id = "cam-1",
            Model = "BirdDog X4 Ultra",
            Ip = ip,
            Mount = new CameraMount("back left", inverted, 0, 0) { PositionSpace = "signed" },
            Latency = new LatencyCalibration(TimeSpan.FromMilliseconds(180), 4),
            UsesReferenceDefaults = false,
        } with
        {
            Fixed = false,
            Status = "calibrated",
            MissingMeasuredFields = [],
        };

    private static CalibrationSet MeasuredSet(CameraCalibration camera) =>
        new([camera], CalibrationSource.File, "/repo/calibration/cameras.json");

    [Fact]
    public void Drive_is_refused_unless_the_flag_is_passed()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", new RecordingViscaSink(), driveRequested: false);

        Assert.Null(drive);
        Assert.Contains("--drive", reason);
    }

    [Fact]
    public void Drive_is_refused_when_the_calibration_file_is_missing()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            CalibrationSet.ReferenceDefaults, "cam-1", new RecordingViscaSink(), driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("not found", reason);
    }

    [Fact]
    public void Drive_is_refused_for_the_fixed_camera()
    {
        var maki = MeasuredCamera() with
        {
            Id = "cam-2s", Ip = "192.168.10.137", Fixed = true, MissingMeasuredFields = [],
        };

        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(maki), "cam-2s", new RecordingViscaSink(), driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("fixed camera", reason);
    }

    [Fact]
    public void Drive_is_refused_when_a_measured_field_is_null_and_says_which()
    {
        var unmeasured = MeasuredCamera() with
        {
            MissingMeasuredFields = ["pan.countsPerDegree", "zoom.hfovDegrees"],
        };

        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(unmeasured), "cam-1", new RecordingViscaSink(), driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("pan.countsPerDegree", reason);
        Assert.Contains("zoom.hfovDegrees", reason);
    }

    [Fact]
    public void Drive_is_refused_when_the_camera_is_not_in_the_file()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-4", new RecordingViscaSink(), driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("not in", reason);
    }

    [Fact]
    public void A_measured_camera_is_drivable_and_a_tick_sends_the_velocity_and_zoom_datagrams()
    {
        var sink = new RecordingViscaSink();
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", sink, driveRequested: true);

        Assert.NotNull(drive);
        Assert.Contains("cam-1", reason);

        var controller = new FramingController(
            TestCamera.Rule(), CameraSetup.FromCalibration(MeasuredCamera()), CameraPose.Origin);

        FramingCommand? command = null;
        for (var i = 0; i < 5; i++)
        {
            command = controller.Step(
                new TargetObservation(500, TopY: 110, BottomY: 210),
                TimeSpan.FromSeconds(i * 0.1));
        }

        Assert.NotNull(command);
        drive!.Send(command!);

        Assert.Equal(2, sink.Sent.Count);

        // Header: 01 00, payload length 9, sequence 1, then the pan/tilt velocity payload.
        var panTilt = sink.Sent[0];
        Assert.Equal(0x01, panTilt[0]);
        Assert.Equal(0x00, panTilt[1]);
        Assert.Equal(0x00, panTilt[2]);
        Assert.Equal(0x09, panTilt[3]);
        Assert.Equal(1u, Sequence(panTilt));
        Assert.Equal(command!.Visca.ToHex(), RecordingViscaSink.Hex(panTilt.AsSpan(8)));

        var zoom = sink.Sent[1];
        Assert.Equal(0x01, zoom[0]);
        Assert.Equal(0x00, zoom[1]);
        Assert.Equal(0x00, zoom[2]);
        Assert.Equal(0x06, zoom[3]);
        Assert.Equal(2u, Sequence(zoom));
        Assert.Equal(command.ViscaZoom.ToHex(), RecordingViscaSink.Hex(zoom.AsSpan(8)));
    }

    [Fact]
    public void A_hold_tick_sends_the_explicit_stops_through_the_drive_path()
    {
        var sink = new RecordingViscaSink();
        var (drive, _) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", sink, driveRequested: true);

        var controller = new FramingController(
            TestCamera.Rule(), CameraSetup.FromCalibration(MeasuredCamera()), CameraPose.Origin);

        drive!.Send(controller.Step(null, TimeSpan.Zero));

        Assert.Equal(
            "81 01 06 01 03 03 03 03 FF",
            RecordingViscaSink.Hex(sink.Sent[0].AsSpan(8)));
        Assert.Equal(
            "81 01 04 07 03 FF",
            RecordingViscaSink.Hex(sink.Sent[1].AsSpan(8)));
    }

    private static uint Sequence(byte[] datagram) =>
        (uint)(datagram[4] << 24 | datagram[5] << 16 | datagram[6] << 8 | datagram[7]);
}
