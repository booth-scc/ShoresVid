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
    public async Task A_live_run_sends_the_datagrams_the_dry_run_prints_for_the_same_assumed_answers()
    {
        // The dry run assumes these read-backs; the simulated camera clamps to exactly these limits,
        // so both sides build their plan from identical inputs. The test parses the *rendered* dry run,
        // not the plan, so the writer itself is under test.
        var assumptions = CalibrationPlan.DefaultAssumptions;
        var plan = CalibrationPlan.BuildFull(Camera, assumptions);
        var rendered = DryRunWriter.Render(Camera, plan, assumptions);
        var printedPlan = HexDatagrams(rendered).Take(plan.Count).ToArray();

        Assert.Equal(plan.Count, printedPlan.Length);

        // The whole live run, not just a prefix: the plan, then the derived moves the runner computes
        // from the fit. Their inputs are deterministic from the plan's assumptions, so the expected
        // tail can be built here with the same public builders the runner uses.
        var expected = new List<string>(printedPlan);
        var sequence = (uint)plan.Count;

        // The runner reads the resting position before it builds the derived moves.
        expected.Add(ViscaPacket.Hex(
            ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), ++sequence)));

        var coldFit = (assumptions.Pan.Max - assumptions.Pan.Min) / 340.0; // PanMechanicalSpanDegrees
        var homePan = assumptions.Pan.Mid;
        var homeTilt = CalibrationPlan.AxisSweepTargets(assumptions.Tilt)[^1];
        var derived = CalibrationPlan.DerivedMoves(homePan, homeTilt, coldFit, assumptions.Pan);

        foreach (var move in derived)
        {
            expected.Add(ViscaPacket.Hex(ViscaPacket.Command(move.Payload, ++sequence)));

            // The runner polls the position after the latency move and after each accuracy move.
            expected.Add(ViscaPacket.Hex(
                ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), ++sequence)));
        }

        var camera = new SimulatedCamera();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        var summary = await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        Assert.Equal(1, summary.Measured);

        var sent = camera.Sent.Select(bytes => ViscaPacket.Hex(bytes)).ToArray();
        Assert.Equal(expected.Count, sent.Length);
        Assert.Equal(expected, sent);
    }

    /// <summary>The datagram lines of a dry-run report, in the order they were printed.</summary>
    private static IEnumerable<string> HexDatagrams(string rendered) =>
        rendered
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length >= 8 && line.Split(' ').All(part => part.Length == 2 &&
                part.All(c => char.IsAsciiHexDigitUpper(c))));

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
    public async Task A_re_run_keeps_a_hand_typed_optical_latency_and_fields_it_did_not_retest()
    {
        var outputPath = Path.Combine(_dir, "cameras.json");

        // What a previous, human-finished session left behind: the optical figure the tool cannot
        // measure, and a speed from an interactive run. This run is non-interactive, so it retests
        // neither.
        var previous = new CameraCalibration
        {
            Id = "cam-1",
            Model = "BirdDog X4 Ultra",
            Ip = "192.168.10.183",
            Status = "calibrated",
            Mount = new MountCalibration
            {
                Position = "back left",
                Inverted = false,
                PositionSpace = "signed",
                HomePanCounts = 0,
                HomeTiltCounts = 0,
            },
            Pan = new AxisCalibration
            {
                CountsPerDegree = 192.75, MinCounts = -32767, MaxCounts = 32767,
                LinearAtExtremes = true, Derivation = "operator-protractor least-squares fit",
            },
            Tilt = new AxisCalibration
            {
                CountsPerDegree = 192.75, MinCounts = -5790, MaxCounts = 17370,
                LinearAtExtremes = true, Derivation = "operator-protractor least-squares fit",
            },
            Zoom = new ZoomCalibration
            {
                MaxPosition = 16384,
                HomePosition = 0,
                WideEnd = "low",
                HfovDegrees =
                [
                    new HfovSample { Position = 0, Hfov = 60 },
                    new HfovSample { Position = 16384, Hfov = 3.5 },
                    new HfovSample { Position = 8192, Hfov = 12 },
                ],
            },
            Speed = new SpeedCalibration
            {
                PanDegPerSecondWide = 12.5,
                PanDegPerSecondTele = 2.5,
                TiltDegPerSecondWide = 9.5,
                TiltDegPerSecondTele = 2.0,
                Method = "previous interactive run",
                SpeedCode = 10,
            },
            LatencyMs = new LatencyCalibration
            {
                CommandToMotion = 180,
                CommandToMotionMethod = "optical: LED + 240 fps phone",
                AbsolutePositionAccuracyCounts = 3,
            },
            ReferenceDefaults = new ReferenceDefaults(),
        };

        CalibrationStore.Save(outputPath, new CalibrationFile { Cameras = [previous], MeasuredAt = "2026-12-01T00:00:00+00:00" });

        var camera = new SimulatedCamera();
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        var summary = await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        Assert.Equal(1, summary.Measured);

        var written = CalibrationStore.Load(outputPath).Cameras.Single(c => c.Id == "cam-1");

        // The optical figure survives, though the tool itself only records a poll lower bound.
        Assert.Equal(180, written.LatencyMs.CommandToMotion);
        Assert.Equal("optical: LED + 240 fps phone", written.LatencyMs.CommandToMotionMethod);
        Assert.NotNull(written.LatencyMs.PositionPollLowerBoundMs);

        // Speed was skipped by this non-interactive run and is carried over unchanged.
        Assert.Equal(12.5, written.Speed.PanDegPerSecondWide);
        Assert.Equal("previous interactive run", written.Speed.Method);

        // Fields this run did measure are the run's own.
        Assert.Equal("signed", written.Mount.PositionSpace);
        Assert.NotNull(written.Pan.CountsPerDegree);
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
