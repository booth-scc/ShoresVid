using ShoresVid.Calibration.Calibration;
using ShoresVid.Calibration.Visca;
using Xunit;

namespace ShoresVid.Calibration.Tests;

/// <summary>
/// The live measurement path, run against a simulated camera over an in-process transport. Nothing
/// is sent on a socket, and no number here is treated as a camera measurement.
///
/// These tests are the seam for two review findings: the dry run must print the packets the live run
/// sends, and the position-poll figure must never be written into <c>commandToMotion</c>.
/// </summary>
public class CalibrationRunnerTests : IDisposable
{
    private static readonly CameraSpec Camera =
        new("cam-1", "BirdDog X4 Ultra", "192.168.10.183", Fixed: false);

    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "calibration-runner-tests-" + Guid.NewGuid().ToString("n"));

    public CalibrationRunnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private RunOptions Options(string outputPath) => new(
        outputPath,
        PositionSpace.Signed,
        AngleSource.Range,
        Interactive: false,
        InquiryTimeout: TimeSpan.FromMilliseconds(200),
        Attempts: 1)
    {
        ProbeNetwork = false,
        MoveTimeout = TimeSpan.FromSeconds(2),
    };

    [Fact]
    public async Task A_live_run_sends_exactly_the_packets_the_dry_run_prints()
    {
        // The dry run assumes these read-backs; the simulated camera clamps to exactly these limits,
        // so both sides build their plan from identical inputs.
        var assumptions = CalibrationPlan.DefaultAssumptions;
        var plan = CalibrationPlan.BuildFull(Camera, assumptions);
        var expected = plan
            .Select((step, index) => ViscaPacket.Hex(CalibrationPlan.Datagram(step, (uint)(index + 1))))
            .ToArray();

        var camera = new SimulatedCamera();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        var summary = await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        Assert.Equal(1, summary.Measured);
        var sent = camera.Sent.Take(expected.Length).Select(bytes => ViscaPacket.Hex(bytes)).ToArray();
        Assert.Equal(expected, sent);
    }

    [Fact]
    public async Task The_position_poll_is_a_lower_bound_and_command_to_motion_stays_null()
    {
        var camera = new SimulatedCamera();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        var written = CalibrationStore.Load(outputPath).Cameras.Single(c => c.Id == "cam-1");

        // The tool cannot see the servo, so it must not claim a command-to-motion figure.
        Assert.Null(written.LatencyMs.CommandToMotion);
        Assert.NotNull(written.LatencyMs.PositionPollLowerBoundMs);
        Assert.Equal(10, written.LatencyMs.PositionPollIntervalMs);
        Assert.Contains("NOT a command-to-motion measurement", written.LatencyMs.CommandToMotionMethod);
        Assert.Equal("partial", written.Status);
    }

    [Fact]
    public async Task The_range_fallback_records_counts_per_degree_and_never_a_speed_from_a_short_move()
    {
        var camera = new SimulatedCamera();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        var written = CalibrationStore.Load(outputPath).Cameras.Single(c => c.Id == "cam-1");

        Assert.NotNull(written.Pan.CountsPerDegree);
        Assert.True(written.Pan.CountsPerDegree > 0);
        Assert.Equal("signed", written.Mount.PositionSpace);

        // No zoom wide end is established in a non-interactive run, so speed is skipped rather than
        // derived from a latency-dominated move.
        Assert.Null(written.Speed.PanDegPerSecondWide);
    }
}
