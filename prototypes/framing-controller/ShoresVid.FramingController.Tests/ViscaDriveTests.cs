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
            FallbackFields = [],
        };

    private static CalibrationSet MeasuredSet(CameraCalibration camera) =>
        new([camera], CalibrationSource.File, "/repo/calibration/cameras.json");

    [Fact]
    public void Drive_is_refused_unless_the_flag_is_passed()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", driveRequested: false);

        Assert.Null(drive);
        Assert.Contains("--drive", reason);
    }

    [Fact]
    public void Drive_is_refused_when_the_calibration_file_is_missing()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            CalibrationSet.ReferenceDefaults, "cam-1", driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("not found", reason);
    }

    [Fact]
    public void Drive_is_refused_for_the_fixed_camera()
    {
        var maki = MeasuredCamera() with
        {
            Id = "cam-2s", Ip = "192.168.10.137", Fixed = true,
        };

        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(maki), "cam-2s", driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("fixed camera", reason);
    }

    [Fact]
    public void Drive_is_refused_when_a_measured_field_is_null_and_says_which()
    {
        // No observed zoom direction: the zoom table cannot be turned into a position.
        var unmeasured = MeasuredCamera() with
        {
            Zoom = new ZoomCalibration(16384, [new HfovSample(0, 58), new HfovSample(16384, 3.175)]),
        };

        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(unmeasured), "cam-1", driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("zoom.wideEnd", reason);
    }

    [Fact]
    public void Drive_is_refused_when_the_position_space_is_unknown()
    {
        var unmeasured = MeasuredCamera() with
        {
            Mount = new CameraMount("back left", Inverted: false, 0, 0) { PositionSpace = null },
        };

        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(unmeasured), "cam-1", driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("mount.positionSpace", reason);
    }

    [Fact]
    public void Drive_is_refused_when_the_camera_is_not_in_the_file()
    {
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-4", driveRequested: true);

        Assert.Null(drive);
        Assert.Contains("not in", reason);
    }

    [Fact]
    public void A_refusal_never_constructs_the_udp_sink()
    {
        var (drive, _) = ViscaDrive.TryCreate(
            CalibrationSet.ReferenceDefaults,
            "cam-1",
            driveRequested: true,
            udpSinkFactory: _ => throw new InvalidOperationException(
                "a refused drive must not construct a socket"));

        Assert.Null(drive);
    }

    [Fact]
    public void A_measured_camera_is_drivable_and_a_tick_sends_the_velocity_and_absolute_zoom()
    {
        var sink = new RecordingViscaSink();
        var (drive, reason) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", driveRequested: true, udpSinkFactory: _ => sink);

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

        // Zoom is the absolute command: 81 01 04 47 + four nibbles + FF, never a velocity form.
        var zoom = sink.Sent[1];
        Assert.Equal(0x01, zoom[0]);
        Assert.Equal(0x00, zoom[1]);
        Assert.Equal(0x00, zoom[2]);
        Assert.Equal(0x09, zoom[3]);
        Assert.Equal(2u, Sequence(zoom));
        Assert.Equal(command.ViscaZoom.ToHex(), RecordingViscaSink.Hex(zoom.AsSpan(8)));
        Assert.StartsWith("81 01 04 47", command.ViscaZoom.ToHex());
        Assert.Equal(9, command.ViscaZoom.ToBytes().Length);
    }

    [Fact]
    public void A_hold_tick_sends_the_explicit_stop_and_the_current_zoom_position()
    {
        var sink = new RecordingViscaSink();
        var (drive, _) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", true, _ => sink);

        var controller = new FramingController(
            TestCamera.Rule(), CameraSetup.FromCalibration(MeasuredCamera()), CameraPose.Origin);

        var hold = controller.Step(null, TimeSpan.Zero);
        drive!.Send(hold);

        Assert.Equal(
            "81 01 06 01 03 03 03 03 FF",
            RecordingViscaSink.Hex(sink.Sent[0].AsSpan(8)));

        // The lens sits at the shot the controller started from (position 0), not at 0xFFFF; assert
        // the literal the calibrated clamp produces for that position.
        Assert.Equal(
            "81 01 04 47 00 00 00 00 FF",
            RecordingViscaSink.Hex(sink.Sent[1].AsSpan(8)));
    }

    [Fact]
    public void Abandoning_a_move_sends_the_pan_tilt_stop()
    {
        var sink = new RecordingViscaSink();
        var (drive, _) = ViscaDrive.TryCreate(
            MeasuredSet(MeasuredCamera()), "cam-1", true, _ => sink);

        drive!.SendStop();

        Assert.Single(sink.Sent);
        Assert.Equal(
            "81 01 06 01 03 03 03 03 FF",
            RecordingViscaSink.Hex(sink.Sent[0].AsSpan(8)));
    }

    [Fact]
    public void The_shipped_example_calibration_is_never_drivable()
    {
        // The example documents the shape with every contract field null; it carries no camera IP and
        // must never pass the drive gate, even though the loader draws with placeholders.
        var path = ExampleFile();
        var set = CalibrationSet.Load(path);

        var camera = Assert.Single(set.Cameras);
        Assert.False(camera.CanDrive);
        Assert.NotEmpty(camera.FallbackFields);
        Assert.True(string.IsNullOrEmpty(camera.Ip));

        var (drive, reason) = ViscaDrive.TryCreate(
            set,
            camera.Id,
            driveRequested: true,
            udpSinkFactory: _ => throw new InvalidOperationException(
                "the example must not construct a socket"));

        Assert.Null(drive);
        Assert.Contains("not measured", reason);
    }

    private static string ExampleFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName, "prototypes", "framing-controller", "calibration", "cameras.example.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("cameras.example.json not found above the test output.");
    }

    private static uint Sequence(byte[] datagram) =>
        (uint)(datagram[4] << 24 | datagram[5] << 16 | datagram[6] << 8 | datagram[7]);
}
