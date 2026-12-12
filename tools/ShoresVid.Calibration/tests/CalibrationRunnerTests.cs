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

    private static RunOptions Options(string outputPath) => new(
        outputPath,
        PositionSpace.Signed,
        AngleSource.Range,
        Interactive: false,
        InquiryTimeout: TimeSpan.FromMilliseconds(200),
        Attempts: 1)
    {
        ProbeNetwork = false,
        MoveAcceptanceTimeout = TimeSpan.FromMilliseconds(5),
        SettlePollInterval = TimeSpan.FromMilliseconds(1),
        SettleStableReads = 2,
        SettleMinimum = TimeSpan.Zero,
        SettleTimeout = TimeSpan.FromSeconds(1),
    };

    [Fact]
    public async Task A_live_run_sends_the_plan_the_dry_run_prints_and_polls_until_each_move_settles()
    {
        // The dry run assumes these read-backs; the simulated camera clamps to exactly these limits,
        // so both sides build their plan from identical inputs. The test parses the *rendered* dry run,
        // not the plan, so the writer itself is under test.
        var assumptions = CalibrationPlan.DefaultAssumptions;
        var plan = CalibrationPlan.BuildFull(Camera, assumptions);
        var rendered = DryRunWriter.Render(Camera, plan, assumptions);
        var printedPlan = HexDatagrams(rendered).Take(plan.Count).ToArray();

        Assert.Equal(plan.Count, printedPlan.Length);

        // The live run sends the plan's payloads in order. Each move is followed by three position
        // observations (pan/tilt then zoom) before the next plan step: the initial read plus the two
        // unchanged reads that prove the head has stopped. Sequence numbers are not compared here:
        // they continue across the settle polls, and ViscaSessionTests owns that rule.
        var expected = new List<string>();
        for (var i = 0; i < plan.Count; i++)
        {
            var payload = PayloadOf(printedPlan[i]);
            expected.Add(payload);

            if (plan[i] is PlanStep.Move or PlanStep.Zoom)
            {
                AddSettleObservations(expected);
            }
        }

        // The whole live run, not just the prefix: the derived moves run from the resting position
        // read in the prelude, so the runner returns there before timing and sampling them.
        expected.Add(PayloadOf(ViscaPacket.Hex(ViscaPacket.Command(
            CalibrationPlan.PanTiltMovePayload(0x0000, 0x0000), 1))));
        AddSettleObservations(expected);
        expected.Add(PayloadOf(ViscaPacket.Hex(
            ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), 1))));

        var coldFit = (assumptions.Pan.Max - assumptions.Pan.Min) / 340.0; // PanMechanicalSpanDegrees
        var derived = CalibrationPlan.DerivedMoves(0x0000, 0x0000, coldFit, assumptions.Pan);

        foreach (var move in derived)
        {
            expected.Add(PayloadOf(ViscaPacket.Hex(ViscaPacket.Command(move.Payload, 1))));

            if (move.Purpose == DerivedPurpose.Latency)
            {
                // The latency probe polls once; the simulated move is visible on that read.
                expected.Add(PayloadOf(ViscaPacket.Hex(
                    ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), 1))));
                continue;
            }

            AddSettleObservations(expected);
            expected.Add(PayloadOf(ViscaPacket.Hex(
                ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), 1))));
        }

        var camera = new SimulatedCamera();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(new StringWriter(), new StringWriter(), _ => null);

        var summary = await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera },
            CancellationToken.None);

        Assert.Equal(1, summary.Measured);

        var sent = camera.Sent
            .Select(bytes => PayloadOf(ViscaPacket.Hex(bytes)))
            .ToArray();
        Assert.Equal(expected.Count, sent.Length);
        Assert.Equal(expected, sent);
    }

    private static void AddSettleObservations(List<string> expected)
    {
        for (var read = 0; read < 3; read++)
        {
            expected.Add(PayloadOf(ViscaPacket.Hex(
                ViscaPacket.Inquiry(ViscaCommands.PanTiltPositionInquiry(), 1))));
            expected.Add(PayloadOf(ViscaPacket.Hex(
                ViscaPacket.Inquiry(ViscaCommands.ZoomPositionInquiry(), 1))));
        }
    }

    /// <summary>The payload of a rendered datagram, with the 8-byte VISCA header removed.</summary>
    private static string PayloadOf(string datagram) =>
        string.Join(' ', datagram.Split(' ').Skip(ViscaPacket.HeaderLength));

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
                HfovEstimateDegrees =
                [
                    new HfovSample { Position = 0, Hfov = 60 },
                    new HfovSample { Position = 16384, Hfov = 3.5 },
                    new HfovSample { Position = 8192, Hfov = 6.64 },
                ],
                HfovEstimateSource = "vendor-derived: test fixture",
            },
            SpeedEstimate = new SpeedEstimateCalibration
            {
                PanDegPerSecondWide = 15,
                PanDegPerSecondTele = 15,
                TiltDegPerSecondWide = 15,
                TiltDegPerSecondTele = 15,
                Source = "assumed conservative cap: test fixture",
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

        // The previous operator fit said "linear"; this range run replaced the fit by assuming
        // linearity, so carrying the old flag forward would be a false claim.
        Assert.Null(written.Pan.LinearAtExtremes);
        Assert.Null(written.Tilt.LinearAtExtremes);

        // The declared geometry and speed cap are hand-authored provenance this run cannot measure;
        // a re-run must preserve both (ADR 0005).
        Assert.Equal(3, written.Zoom.HfovEstimateDegrees.Count);
        Assert.Equal("vendor-derived: test fixture", written.Zoom.HfovEstimateSource);
        Assert.NotNull(written.SpeedEstimate);
        Assert.Equal(15, written.SpeedEstimate.PanDegPerSecondWide);
        Assert.Equal("assumed conservative cap: test fixture", written.SpeedEstimate.Source);
    }

    [Fact]
    public async Task A_wide_end_assumption_stays_out_of_the_observed_zoom_direction()
    {
        var camera = new SimulatedCamera();
        var output = new StringWriter();
        var outputPath = Path.Combine(_dir, "cameras.json");
        var runner = new CalibrationRunner(output, new StringWriter(), _ => null);

        await runner.RunAsync(
            [Camera],
            Options(outputPath) with { TransportFactory = _ => camera, WideEnd = "low" },
            CancellationToken.None);

        var written = CalibrationStore.Load(outputPath).Cameras.Single(c => c.Id == "cam-1");

        // --wide-end is an assumption used to locate the zoom ends for the timed moves. The
        // contract's zoom.wideEnd means "observed", so an assumed direction is not written; ADR
        // 0005's declared estimate supplies the direction to the app instead.
        Assert.Null(written.Zoom.WideEnd);

        // The speed path ran rather than being skipped for a missing wide end...
        Assert.Contains("speed (pan):", output.ToString());

        // ...and a run that measured no speed must not leave a method describing one.
        Assert.Null(written.Speed.Method);
        Assert.Null(written.Speed.PanDegPerSecondWide);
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

        // The range method assumes linearity; it must not claim to have tested it, and its nine
        // sweep points are not operator samples.
        Assert.Null(written.Pan.LinearAtExtremes);
        Assert.Null(written.Tilt.LinearAtExtremes);
        Assert.Null(written.Pan.Samples);
        Assert.Null(written.Tilt.Samples);

        // No zoom wide end is established in a non-interactive run, so speed is skipped rather than
        // derived from a latency-dominated move.
        Assert.Null(written.Speed.PanDegPerSecondWide);

        // The file-level note must stop claiming that no powered run ever completed.
        Assert.DoesNotContain(
            "No powered calibration run",
            CalibrationStore.Load(outputPath).Notes ?? string.Empty);
    }
}
