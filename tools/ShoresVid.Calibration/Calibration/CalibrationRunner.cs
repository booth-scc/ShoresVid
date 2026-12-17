using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using ShoresVid.Calibration.Visca;

namespace ShoresVid.Calibration.Calibration;

public enum AngleSource
{
    /// <summary>Operator reads a protractor at each commanded point. The documented runbook method.</summary>
    Operator,

    /// <summary>Derive from the visited end stops and the vendor mechanical range. Faster, assumes linearity.</summary>
    Range,
}

public sealed record RunOptions(
    string OutputPath,
    PositionSpace Space,
    AngleSource Angles,
    bool Interactive,
    TimeSpan InquiryTimeout,
    int Attempts)
{
    /// <summary>
    /// Assumed zoom direction for a non-interactive run (<c>low</c> or <c>high</c>), so the speed
    /// measurement can run without the operator's visual answer. Recorded as an assumption.
    /// </summary>
    public string? WideEnd { get; init; }

    /// <summary>How long to wait for a move's ACK/completion before polling the position instead.</summary>
    public TimeSpan MoveAcceptanceTimeout { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>How long the observed position may take to stop changing after a move.</summary>
    public TimeSpan SettleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan SettlePollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Consecutive unchanged observations that count as "the head has stopped".</summary>
    public int SettleStableReads { get; init; } = 3;

    /// <summary>Poll interval while timing a speed move's motion window.</summary>
    public TimeSpan SpeedPollInterval { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Observe for at least this long before accepting stability: a move does not start within
    /// one poll interval, so the unchanged pre-move position would otherwise look settled.
    /// </summary>
    public TimeSpan SettleMinimum { get; init; } = TimeSpan.FromSeconds(2);

    public bool ProbeNetwork { get; init; } = true;

    /// <summary>
    /// Overrides the UDP transport. Tests pass an in-process simulated camera so no socket is opened;
    /// production leaves it null and gets <see cref="UdpViscaTransport"/>.
    /// </summary>
    public Func<string, IViscaTransport>? TransportFactory { get; init; }
}

public sealed record RunSummary(
    int Measured,
    int Fixed,
    int Failed,
    IReadOnlyList<string> FailedIds);

/// <summary>
/// Runs the measurement session against powered cameras. Every failure is reported with the
/// evidence behind it (ICMP, TCP 8080, VISCA) and nothing is written for that camera.
///
/// The pan/tilt/zoom datagrams come from <see cref="CalibrationPlan"/> — the same list
/// <c>--dry-run</c> prints — so the reviewed packets and the sent packets cannot diverge. Only the
/// speed, latency and accuracy moves are derived after the fit, because their targets depend on
/// counts/degree.
/// </summary>
public sealed class CalibrationRunner
{
    private const double PanMechanicalSpanDegrees = 340;
    private const double TiltMechanicalSpanDegrees = 120;
    private const int SpeedCode = 10;

    /// <summary>Poll interval for the command-to-motion lower bound. Not an optical measurement.</summary>
    private const int PollIntervalMs = 10;

    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly Func<string, string?> _prompt;

    /// <summary>Set per camera: how this run observes that the head has actually stopped.</summary>
    private Func<CancellationToken, Task<PtzSample>> _observe = _ =>
        Task.FromException<PtzSample>(new InvalidOperationException("No position observer is configured."));

    public CalibrationRunner(TextWriter output, TextWriter error, Func<string, string?> prompt)
    {
        _out = output;
        _error = error;
        _prompt = prompt;
    }

    public async Task<RunSummary> RunAsync(
        IReadOnlyList<CameraSpec> cameras,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var file = CalibrationStore.Load(options.OutputPath);
        var measured = 0;
        var fixedCameras = 0;
        var failed = new List<string>();

        foreach (var spec in cameras)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (spec.Fixed)
            {
                fixedCameras++;
                _out.WriteLine($"{spec.Id} ({spec.Model}) is fixed: no PTZ calibration expected; skipped.");
                continue;
            }

            _out.WriteLine();
            _out.WriteLine($"== {spec.Id} ({spec.Model}) at {spec.Ip}");

            var camera = await RunCameraAsync(spec, options, cancellationToken).ConfigureAwait(false);
            if (camera is null)
            {
                failed.Add(spec.Id);
                continue;
            }

            CalibrationStore.Upsert(file, camera);
            file.MeasuredAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture);
            file.Notes =
                "Measured by tools/ShoresVid.Calibration. Null fields were not measured; " +
                "referenceDefaults are vendor values, not measurements.";
            CalibrationStore.Save(options.OutputPath, file);
            measured++;
            _out.WriteLine($"   wrote {spec.Id} to {options.OutputPath}");
        }

        if (measured == 0 && failed.Count == 0 && fixedCameras == 0)
        {
            _out.WriteLine("No cameras were selected.");
        }

        return new RunSummary(measured, fixedCameras, failed.Count, failed);
    }

    private async Task<CameraCalibration?> RunCameraAsync(
        CameraSpec spec,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var probe = options.ProbeNetwork
            ? await ProbeNetworkAsync(spec.Ip, cancellationToken).ConfigureAwait(false)
            : NetworkProbe.Unknown;

        _out.WriteLine($"   ICMP: {probe.IcmpDescription}");
        _out.WriteLine($"   TCP 8080: {probe.RestDescription}");
        if (probe.FirmwareVersion is not null)
        {
            _out.WriteLine($"   firmware: {probe.FirmwareVersion}");
        }

        using var transport = options.TransportFactory?.Invoke(spec.Ip)
                              ?? new UdpViscaTransport(spec.Ip);
        using var session = new ViscaSession(
            spec.Ip,
            transport,
            timeout: options.InquiryTimeout,
            attempts: options.Attempts);

        _observe = async observeToken =>
        {
            var panTilt = await session.ReadPanTiltAsync(observeToken).ConfigureAwait(false);
            var zoom = await session.ReadZoomAsync(observeToken).ConfigureAwait(false);
            return new PtzSample(panTilt.PanCounts, panTilt.TiltCounts, zoom);
        };

        try
        {
            return await MeasureAsync(spec, session, options, cancellationToken).ConfigureAwait(false);
        }
        catch (ViscaFailure failure)
        {
            PrintDiagnosis(spec, probe, failure);
            return null;
        }
    }

    private async Task<CameraCalibration> MeasureAsync(
        CameraSpec spec,
        ViscaSession session,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        // What the file already holds for this camera: a hand-typed optical latency, and any measured
        // field this run will not retest, must survive the rewrite.
        var previous = CalibrationStore.Load(options.OutputPath).Cameras
            .FirstOrDefault(c => string.Equals(c.Id, spec.Id, StringComparison.OrdinalIgnoreCase));

        var space = options.Space;
        var preludeResults = await RunPlanAsync(
                session, CalibrationPlan.Prelude(spec, space), options, cancellationToken)
            .ConfigureAwait(false);

        _out.WriteLine("   reading the resting position");
        var homePan = preludeResults[0].Pan ?? 0;
        var homeTilt = preludeResults[0].Tilt ?? 0;
        var homeZoom = preludeResults[1].Zoom ?? 0;
        _out.WriteLine($"   home pan/tilt 0x{homePan:X4}/0x{homeTilt:X4}, zoom 0x{homeZoom:X4}");

        var camera = new CameraCalibration
        {
            Id = spec.Id,
            Model = spec.Model,
            Ip = spec.Ip,
            Fixed = false,
            Status = "partial",
            Notes = previous?.Notes,
            Mount = new MountCalibration
            {
                HomePanCounts = ToCounts(homePan, space),
                HomeTiltCounts = ToCounts(homeTilt, space),
                PositionSpace = space.ToString().ToLowerInvariant(),
            },
            Zoom = new ZoomCalibration
            {
                HomePosition = homeZoom,
                MaxPosition = null,
                HfovDegrees = [],
            },
            Pan = new AxisCalibration(),
            Tilt = new AxisCalibration(),
            Speed = new SpeedCalibration
            {
                Method =
                    $"absolute move of at least {CalibrationMath.MinimumSpeedTravelDegrees:0} deg at " +
                    $"speed code {SpeedCode}, timed from the first observed motion to the last " +
                    "position change by polling; excludes command latency and the final settle",
                SpeedCode = SpeedCode,
            },
            ReferenceDefaults = new ReferenceDefaults(),
        };

        ReadMount(camera, options);

        space = SettlePositionSpace(options, preludeResults);
        _out.WriteLine($"   position space: {space.ToString().ToLowerInvariant()}");
        camera.Mount.HomePanCounts = ToCounts(homePan, space);
        camera.Mount.HomeTiltCounts = ToCounts(homeTilt, space);
        camera.Mount.PositionSpace = space.ToString().ToLowerInvariant();

        var endStopResults = await RunPlanAsync(
                session, CalibrationPlan.EndStopProbe(spec, space), options, cancellationToken)
            .ConfigureAwait(false);

        var panRange = RangeFrom(endStopResults, "pan", space);
        var tiltRange = RangeFrom(endStopResults, "tilt", space);
        _out.WriteLine(
            $"   visited pan {panRange.Min}-{panRange.Max}, tilt {tiltRange.Min}-{tiltRange.Max}");

        // A camera that was still moving when the end stops were read can produce an inverted or
        // collapsed range. Refuse it explicitly rather than letting the sweep arithmetic fail.
        foreach (var (axis, range) in new[] { ("pan", panRange), ("tilt", tiltRange) })
        {
            if (range.Min >= range.Max)
            {
                throw new ViscaFailure(
                    ViscaFailureKind.Measurement,
                    spec.Ip,
                    $"The {axis} end stops did not separate (min {range.Min}, max {range.Max} counts). " +
                    "The camera was still moving or the position read-back is stale; nothing was written.");
            }
        }

        var assumptions = new SweepAssumptions(space, panRange, tiltRange);
        var plan = CalibrationPlan.Build(spec, assumptions);
        await RunSweepsAsync(session, camera, plan, panRange, tiltRange, space, options, cancellationToken)
            .ConfigureAwait(false);

        _out.WriteLine(
            $"   pan {camera.Pan.CountsPerDegree:0.###} counts/deg (linear {camera.Pan.LinearAtExtremes}); " +
            $"tilt {camera.Tilt.CountsPerDegree:0.###} counts/deg (linear {camera.Tilt.LinearAtExtremes})");

        if (camera.Pan.CountsPerDegree is > 0 && camera.Tilt.CountsPerDegree is > 0)
        {
            await MeasureSpeedAsync(session, camera, space, panRange, tiltRange, options, cancellationToken)
                .ConfigureAwait(false);

            // A skipped speed measurement must not leave a method string describing a measurement that
            // never happened; the carry-forward then restores a previous run's method with its values.
            var measuredAnySpeed =
                camera.Speed.PanDegPerSecondWide is not null ||
                camera.Speed.PanDegPerSecondTele is not null ||
                camera.Speed.TiltDegPerSecondWide is not null ||
                camera.Speed.TiltDegPerSecondTele is not null;
            if (!measuredAnySpeed)
            {
                camera.Speed.Method = null;
                camera.Speed.SpeedCode = null;
            }
        }

        await MeasureLatencyAndAccuracyAsync(
                session, camera, space, panRange, homePan, homeTilt, options, cancellationToken)
            .ConfigureAwait(false);

        CarryForward(camera, previous);
        camera.Status = IsComplete(camera) ? "calibrated" : "partial";
        _out.WriteLine($"   {camera.Id}: {camera.Status}");
        return camera;
    }

    /// <summary>
    /// Keeps what this run did not measure. The tool cannot see the servo, so a hand-typed optical
    /// <c>commandToMotion</c> must not be erased by a re-run; the same goes for any measured field a
    /// non-interactive run skips (speed, HFOV, mount, an axis it could not sweep). This mirrors how
    /// <c>Notes</c> is preserved, and only fills nulls: a value measured this run always wins.
    /// </summary>
    private static void CarryForward(CameraCalibration measured, CameraCalibration? previous)
    {
        if (previous is null)
        {
            return;
        }

        // A hand-typed optical figure and the method that describes it travel together: the method
        // must not be left describing this run's poll bound while the figure becomes the optical one.
        if (previous.LatencyMs.CommandToMotion is not null && measured.LatencyMs.CommandToMotion is null)
        {
            measured.LatencyMs.CommandToMotion = previous.LatencyMs.CommandToMotion;
            measured.LatencyMs.CommandToMotionMethod = previous.LatencyMs.CommandToMotionMethod;
        }

        measured.LatencyMs.CommandToAck ??= previous.LatencyMs.CommandToAck;

        measured.Speed.PanDegPerSecondWide ??= previous.Speed.PanDegPerSecondWide;
        measured.Speed.PanDegPerSecondTele ??= previous.Speed.PanDegPerSecondTele;
        measured.Speed.TiltDegPerSecondWide ??= previous.Speed.TiltDegPerSecondWide;
        measured.Speed.TiltDegPerSecondTele ??= previous.Speed.TiltDegPerSecondTele;
        measured.Speed.Method ??= previous.Speed.Method;
        measured.Speed.SpeedCode ??= previous.Speed.SpeedCode;

        if (measured.Zoom.HfovDegrees.Count == 0 && previous.Zoom.HfovDegrees.Count > 0)
        {
            measured.Zoom.HfovDegrees = previous.Zoom.HfovDegrees;
        }

        // The vendor-derived estimate is hand-authored provenance, not a field this run measures;
        // a re-run must not erase it (ADR 0005).
        if (measured.Zoom.HfovEstimateDegrees.Count == 0 &&
            previous.Zoom.HfovEstimateDegrees.Count > 0)
        {
            measured.Zoom.HfovEstimateDegrees = previous.Zoom.HfovEstimateDegrees;
        }

        measured.Zoom.HfovEstimateSource ??= previous.Zoom.HfovEstimateSource;
        measured.SpeedEstimate ??= previous.SpeedEstimate;
        measured.Zoom.WideEnd ??= previous.Zoom.WideEnd;
        measured.Zoom.MaxPosition ??= previous.Zoom.MaxPosition;
        measured.Zoom.HomePosition ??= previous.Zoom.HomePosition;

        measured.Mount.Position ??= previous.Mount.Position;
        measured.Mount.Inverted ??= previous.Mount.Inverted;
        measured.Mount.PositionSpace ??= previous.Mount.PositionSpace;
        measured.Mount.HomePanCounts ??= previous.Mount.HomePanCounts;
        measured.Mount.HomeTiltCounts ??= previous.Mount.HomeTiltCounts;

        measured.Pan.CountsPerDegree ??= previous.Pan.CountsPerDegree;
        measured.Pan.MinCounts ??= previous.Pan.MinCounts;
        measured.Pan.MaxCounts ??= previous.Pan.MaxCounts;
        measured.Pan.Derivation ??= previous.Pan.Derivation;

        measured.Tilt.CountsPerDegree ??= previous.Tilt.CountsPerDegree;
        measured.Tilt.MinCounts ??= previous.Tilt.MinCounts;
        measured.Tilt.MaxCounts ??= previous.Tilt.MaxCounts;
        measured.Tilt.Derivation ??= previous.Tilt.Derivation;

        // LinearAtExtremes is deliberately not carried forward: a range run overwrites the
        // counts-per-degree with a value derived by assuming linearity, so a flag from an earlier
        // operator fit would claim a test this run did not perform.
    }

    /// <summary>Executes exactly the datagrams the plan names, one per step, collecting read-backs.</summary>
    private async Task<List<StepResult>> RunPlanAsync(
        ViscaSession session,
        IReadOnlyList<PlanStep> plan,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var results = new List<StepResult>(plan.Count);
        foreach (var step in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await ExecuteStepAsync(session, step, options, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    private async Task<StepResult> ExecuteStepAsync(
        ViscaSession session,
        PlanStep step,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        switch (step)
        {
            case PlanStep.Inquiry { Kind: PlanInquiry.PanTiltPosition }:
                var panTilt = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
                return new StepResult(step, panTilt.PanCounts, panTilt.TiltCounts, null);

            case PlanStep.Inquiry { Kind: PlanInquiry.ZoomPosition }:
                var zoom = await session.ReadZoomAsync(cancellationToken).ConfigureAwait(false);
                return new StepResult(step, null, null, zoom);

            case PlanStep.Move move:
                await MoveAsync(session, move, options, cancellationToken).ConfigureAwait(false);
                return new StepResult(step, null, null, null);

            case PlanStep.Zoom zoomMove:
                await MoveZoomAsync(session, zoomMove.Position, options, cancellationToken)
                    .ConfigureAwait(false);
                return new StepResult(step, null, null, null);

            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, "Unknown plan step.");
        }
    }

    private PositionSpace SettlePositionSpace(RunOptions options, IReadOnlyList<StepResult> prelude)
    {
        var atZero = prelude[3];
        var atHalf = prelude[5];
        _out.WriteLine(
            $"   after 0x0000/0x0000: pan 0x{(atZero.Pan ?? 0):X4}, tilt 0x{(atZero.Tilt ?? 0):X4}");
        _out.WriteLine(
            $"   after 0x8000/0x8000: pan 0x{(atHalf.Pan ?? 0):X4}, tilt 0x{(atHalf.Tilt ?? 0):X4}");

        if (!options.Interactive)
        {
            return options.Space;
        }

        var atCentre = AskBool(
            "Did the 0x0000/0x0000 move put the head at the mechanical centre (not an end stop)? (y/n):");
        if (atCentre is null)
        {
            _out.WriteLine($"   no answer; keeping the configured {options.Space} space.");
            return options.Space;
        }

        // "Yes, zero is the centre" means signed counts; "no" means 0x8000 is the centre.
        return atCentre.Value ? PositionSpace.Signed : PositionSpace.Unsigned;
    }

    private async Task RunSweepsAsync(
        ViscaSession session,
        CameraCalibration camera,
        IReadOnlyList<PlanStep> plan,
        AxisRange panRange,
        AxisRange tiltRange,
        PositionSpace space,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        foreach (var (axis, range) in new[] { ("pan", panRange), ("tilt", tiltRange) })
        {
            if (range.SweepHalfSpan < 100)
            {
                throw new ViscaFailure(
                    ViscaFailureKind.Measurement,
                    "camera",
                    $"The {axis} read-back span is too small to calibrate " +
                    $"({range.Min} to {range.Max} counts).");
            }
        }

        var panSamples = new List<CountAngleSample>();
        var tiltSamples = new List<CountAngleSample>();
        var panReadBacks = new List<int>();
        var tiltReadBacks = new List<int>();
        var hfovSamples = new List<HfovSample>();
        var maxZoom = 0;
        bool? lowIsWide = null;
        var zoomPoint = 0;

        foreach (var step in plan)
        {
            var result = await ExecuteStepAsync(session, step, options, cancellationToken)
                .ConfigureAwait(false);

            if (step is PlanStep.Inquiry { Kind: PlanInquiry.ZoomPosition })
            {
                zoomPoint++;
                var zoomRead = result.Zoom ?? 0;
                maxZoom = Math.Max(maxZoom, zoomRead);
                _out.WriteLine(
                    $"   zoom point {zoomPoint}/{CalibrationPlan.SweepPoints}: read back 0x{zoomRead:X4}");

                if (options.Interactive && lowIsWide is null)
                {
                    lowIsWide = AskBool("Is 0x0000 the wide end of the zoom? (y/n):");
                }

                if (options.Interactive)
                {
                    var width = AskDouble("Visible target width at this zoom, metres (blank to skip):");
                    var distance = AskDouble("Distance from camera to the target, metres (blank to skip):");
                    if (width is > 0 && distance is > 0)
                    {
                        hfovSamples.Add(new HfovSample
                        {
                            Position = zoomRead,
                            Hfov = CalibrationMath.HorizontalFieldOfViewDegrees(width.Value, distance.Value),
                        });
                    }
                }

                continue;
            }

            if (step is PlanStep.Inquiry { Kind: PlanInquiry.PanTiltPosition } inquiry &&
                inquiry.Axis is { } axis)
            {
                var counts = ToCounts(axis == PlanAxis.Pan ? result.Pan ?? 0 : result.Tilt ?? 0, space);
                var readBacks = axis == PlanAxis.Pan ? panReadBacks : tiltReadBacks;
                var samples = axis == PlanAxis.Pan ? panSamples : tiltSamples;
                var span = axis == PlanAxis.Pan ? PanMechanicalSpanDegrees : TiltMechanicalSpanDegrees;

                readBacks.Add(counts);
                RecordAxisPoint(
                    axis == PlanAxis.Pan ? "pan" : "tilt",
                    inquiry.Point ?? readBacks.Count,
                    counts,
                    samples,
                    span,
                    options);
            }
        }

        camera.Pan = BuildAxisCalibration(
            "pan", panRange, panReadBacks, panSamples, PanMechanicalSpanDegrees, options);
        camera.Tilt = BuildAxisCalibration(
            "tilt", tiltRange, tiltReadBacks, tiltSamples, TiltMechanicalSpanDegrees, options);

        camera.Zoom.HfovDegrees = hfovSamples.OrderBy(s => s.Position).ToList();
        camera.Zoom.MaxPosition = maxZoom;

        if (hfovSamples.Count >= 2)
        {
            var low = hfovSamples.MinBy(s => s.Position)!;
            var high = hfovSamples.MaxBy(s => s.Position)!;
            camera.Zoom.WideEnd = low.Hfov >= high.Hfov ? "low" : "high";
            _out.WriteLine(
                $"   HFOV: {low.Position} -> {low.Hfov:0.##} deg, " +
                $"{high.Position} -> {high.Hfov:0.##} deg ({hfovSamples.Count} points)");
        }
        else if (lowIsWide is not null)
        {
            camera.Zoom.WideEnd = lowIsWide.Value ? "low" : "high";
        }
    }

    private void RecordAxisPoint(
        string axis,
        int point,
        int counts,
        List<CountAngleSample> samples,
        double mechanicalSpanDegrees,
        RunOptions options)
    {
        var fraction = (point - 1 - (CalibrationPlan.SweepPoints - 1) / 2.0) /
                       ((CalibrationPlan.SweepPoints - 1) / 2.0);
        _out.WriteLine($"   {axis} point {point}/{CalibrationPlan.SweepPoints}: read back {counts}");

        if (!options.Interactive)
        {
            samples.Add(new CountAngleSample(fraction * mechanicalSpanDegrees / 2, counts));
            return;
        }

        var angle = AskDouble(
            $"Measured {axis} angle at this point in degrees (relative to home, blank to skip):");
        if (angle is not null)
        {
            samples.Add(new CountAngleSample(angle.Value, counts));
        }
    }

    private AxisCalibration BuildAxisCalibration(
        string axis,
        AxisRange range,
        List<int> readBacks,
        List<CountAngleSample> samples,
        double mechanicalSpanDegrees,
        RunOptions options)
    {
        var calibration = new AxisCalibration
        {
            MinCounts = readBacks.Count == 0 ? range.Min : Math.Min(range.Min, readBacks.Min()),
            MaxCounts = readBacks.Count == 0 ? range.Max : Math.Max(range.Max, readBacks.Max()),
            Samples = samples.Count,
        };

        if (options.Angles == AngleSource.Operator)
        {
            var fit = CalibrationMath.FitAxis(samples);
            if (fit is null)
            {
                throw new ViscaFailure(
                    ViscaFailureKind.Measurement,
                    "camera",
                    $"The {axis} sweep produced {samples.Count} usable angle samples; " +
                    "at least two distinct angles are required. Re-run and enter the protractor readings.");
            }

            calibration.CountsPerDegree = fit.CountsPerDegree;
            calibration.MaxResidualDegrees = fit.MaxResidualDegrees;
            calibration.LinearAtExtremes = fit.IsLinear;
            calibration.Derivation = "operator-protractor least-squares fit";
            _out.WriteLine(
                $"   {axis} fit: {fit.CountsPerDegree:0.###} counts/deg, " +
                $"max residual {fit.MaxResidualDegrees:0.###} deg over {fit.SampleCount} points");
            return calibration;
        }

        calibration.CountsPerDegree = CalibrationMath.CountsPerDegreeFromRange(
            calibration.MinCounts!.Value,
            calibration.MaxCounts!.Value,
            mechanicalSpanDegrees);
        calibration.Derivation =
            "mechanical-range: visited end-stop span / vendor mechanical range; linearity assumed";

        // This method cannot test linearity: it assumes it. Leaving the flag null says so; a
        // midpoint comparison would instead claim a linearity test that never happened (and would
        // report "non-linear" for a mount whose zero is not the middle of its travel, as on tilt).
        calibration.LinearAtExtremes = null;

        // The nine sweep points exist only to carry operator readings; this run has none.
        calibration.Samples = null;
        _out.WriteLine(
            $"   {axis} range: {calibration.CountsPerDegree:0.###} counts/deg from " +
            $"{calibration.MinCounts}..{calibration.MaxCounts} over {mechanicalSpanDegrees} deg");
        return calibration;
    }

    private async Task MeasureSpeedAsync(
        ViscaSession session,
        CameraCalibration camera,
        PositionSpace space,
        AxisRange panRange,
        AxisRange tiltRange,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        // A non-interactive run cannot see the picture, so --wide-end states the direction. It is an
        // assumption, not an observation: zoom.wideEnd stays null in the file and the speed figure
        // records which end was assumed (ADR 0005).
        var assumedWideEnd = camera.Zoom.WideEnd is null ? options.WideEnd : null;
        var wideEnd = camera.Zoom.WideEnd ?? options.WideEnd;
        var maxZoom = camera.Zoom.MaxPosition ?? 0x4000;

        var wide = wideEnd switch
        {
            "low" => 0x0000,
            "high" => maxZoom,
            _ => (int?)null,
        };
        if (wide is null)
        {
            _out.WriteLine(options.Interactive
                ? "   speed: skipped because the wide end of the zoom was not established."
                : "   speed: skipped because the wide end of the zoom was not established; " +
                  "pass --wide-end low|high to measure it without a prompt.");
            return;
        }

        var tele = wide == 0x0000 ? maxZoom : 0x0000;

        camera.Speed.PanDegPerSecondWide = await MeasureOneSpeedAsync(
            session, pan: true, wide.Value, camera.Pan.CountsPerDegree!.Value, space, panRange,
            options, cancellationToken).ConfigureAwait(false);
        camera.Speed.PanDegPerSecondTele = await MeasureOneSpeedAsync(
            session, pan: true, tele, camera.Pan.CountsPerDegree!.Value, space, panRange,
            options, cancellationToken).ConfigureAwait(false);
        camera.Speed.TiltDegPerSecondWide = await MeasureOneSpeedAsync(
            session, pan: false, wide.Value, camera.Tilt.CountsPerDegree!.Value, space, tiltRange,
            options, cancellationToken).ConfigureAwait(false);
        camera.Speed.TiltDegPerSecondTele = await MeasureOneSpeedAsync(
            session, pan: false, tele, camera.Tilt.CountsPerDegree!.Value, space, tiltRange,
            options, cancellationToken).ConfigureAwait(false);

        _out.WriteLine(
            $"   speed: pan {camera.Speed.PanDegPerSecondWide:0.#}/{camera.Speed.PanDegPerSecondTele:0.#} deg/s " +
            $"(wide/tele), tilt {camera.Speed.TiltDegPerSecondWide:0.#}/{camera.Speed.TiltDegPerSecondTele:0.#}");

        var measuredAnySpeed =
            camera.Speed.PanDegPerSecondWide is not null ||
            camera.Speed.PanDegPerSecondTele is not null ||
            camera.Speed.TiltDegPerSecondWide is not null ||
            camera.Speed.TiltDegPerSecondTele is not null;
        if (measuredAnySpeed && assumedWideEnd is not null)
        {
            camera.Speed.Method =
                $"{camera.Speed.Method}; the wide end of the zoom was assumed '{assumedWideEnd}' " +
                "from --wide-end, not observed";
        }
    }

    /// <summary>
    /// One timed absolute move. The move must be long enough that the fixed command delay and the
    /// acceleration ramp do not dominate the average: a ~30-count move measures latency, not speed.
    /// The rate comes from the read-backs either side of the move.
    /// </summary>
    private async Task<double?> MeasureOneSpeedAsync(
        ViscaSession session,
        bool pan,
        int zoomPosition,
        double countsPerDegree,
        PositionSpace space,
        AxisRange axis,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        await MoveZoomAsync(session, zoomPosition, options, cancellationToken).ConfigureAwait(false);
        var home = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        var panCounts = ToCounts(home.PanCounts, space);
        var tiltCounts = ToCounts(home.TiltCounts, space);
        var current = pan ? panCounts : tiltCounts;

        var wanted = (int)Math.Round(CalibrationMath.MinimumSpeedTravelDegrees * countsPerDegree);
        var positiveRoom = axis.Max - current;
        var negativeRoom = current - axis.Min;
        var direction = positiveRoom >= negativeRoom ? 1 : -1;
        var room = direction > 0 ? positiveRoom : negativeRoom;
        var delta = Math.Min(wanted, room);
        if (delta < wanted)
        {
            _out.WriteLine(
                $"   speed ({(pan ? "pan" : "tilt")}): skipped, only {delta} counts of travel available " +
                $"and {wanted} are needed for a {CalibrationMath.MinimumSpeedTravelDegrees:0} deg move.");
            return null;
        }

        var target = current + direction * delta;
        var payload = CalibrationPlan.PanTiltMovePayload(
            pan ? target : panCounts,
            pan ? tiltCounts : target,
            SpeedCode,
            SpeedCode);

        await session
            .SendMoveAsync(payload, options.MoveAcceptanceTimeout, cancellationToken)
            .ConfigureAwait(false);

        // Time the motion window from the first changed position to the last changed position.
        // The completion reply cannot time it: it is not dependable on this firmware.
        var window = await MeasureMotionWindowAsync(
                session, pan, current, space, options, cancellationToken)
            .ConfigureAwait(false);
        if (window is null)
        {
            _out.WriteLine(
                $"   speed ({(pan ? "pan" : "tilt")}): discarded, no motion window could be observed.");
            return null;
        }

        var speed = CalibrationMath.SpeedFromReadBacks(
            current, window.Value.EndCounts, countsPerDegree, window.Value.Duration);
        if (speed is null)
        {
            _out.WriteLine(
                $"   speed ({(pan ? "pan" : "tilt")}): discarded, the move took " +
                $"{window.Value.Duration.TotalMilliseconds:0} ms over " +
                $"{Math.Abs(window.Value.EndCounts - current) / countsPerDegree:0.#} deg, " +
                "which is too short to separate from command latency.");
            return null;
        }

        return speed.DegreesPerSecond;
    }

    /// <summary>
    /// Times the part of a move where the axis is actually changing, by polling until the position
    /// first moves and then until it stops. This excludes command latency and the final settle,
    /// neither of which belongs in a degrees-per-second figure.
    /// </summary>
    private async Task<(int EndCounts, TimeSpan Duration)?> MeasureMotionWindowAsync(
        ViscaSession session,
        bool pan,
        int startCounts,
        PositionSpace space,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        var observations = new List<TimedPosition>();

        while (elapsed.Elapsed < options.SettleTimeout)
        {
            await Task.Delay(options.SpeedPollInterval, cancellationToken).ConfigureAwait(false);
            var position = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
            observations.Add(new TimedPosition(
                elapsed.Elapsed,
                ToCounts(pan ? position.PanCounts : position.TiltCounts, space)));

            // The window is measured from the observations themselves. The inquiry round trip is
            // 100-400 ms on this camera, so the nominal poll delay is not the spacing of the reads
            // and must not be used to trim the stability tail.
            if (SpeedWindow.From(observations, startCounts, options.SettleStableReads) is { } window)
            {
                return window;
            }
        }

        return null;
    }

    private async Task MeasureLatencyAndAccuracyAsync(
        ViscaSession session,
        CameraCalibration camera,
        PositionSpace space,
        AxisRange panRange,
        int restingPanRaw,
        int restingTiltRaw,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        if (camera.Pan.CountsPerDegree is not > 0)
        {
            return;
        }

        // Start from the recorded resting position. The derived moves assume room for ±2°, and the
        // accuracy figure should describe the same place on every run. After the speed sweep the
        // head is wherever the last timed move left it, which can clamp these moves flat against an
        // end stop and report a meaningless zero error.
        await MoveRawAsync(
                session,
                CalibrationPlan.PanTiltMovePayload(restingPanRaw, restingTiltRaw),
                options,
                cancellationToken)
            .ConfigureAwait(false);

        var countsPerDegree = camera.Pan.CountsPerDegree.Value;
        var home = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        var homePan = ToCounts(home.PanCounts, space);
        var homeTilt = ToCounts(home.TiltCounts, space);

        // One builder for these moves: the dry run prints the same payloads from the same code.
        var moves = CalibrationPlan.DerivedMoves(homePan, homeTilt, countsPerDegree, panRange);
        var latencyMove = moves.Single(m => m.Purpose == DerivedPurpose.Latency);

        var stopwatch = Stopwatch.StartNew();
        await session
            .SendWithoutWaitingAsync(latencyMove.Payload, cancellationToken)
            .ConfigureAwait(false);

        while (stopwatch.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(PollIntervalMs, cancellationToken).ConfigureAwait(false);
            var position = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
            if (ToCounts(position.PanCounts, space) != homePan)
            {
                camera.LatencyMs.PositionPollLowerBoundMs = stopwatch.Elapsed.TotalMilliseconds;
                camera.LatencyMs.PositionPollIntervalMs = PollIntervalMs;
                camera.LatencyMs.CommandToMotionMethod =
                    "NOT a command-to-motion measurement. Position polled every " +
                    $"{PollIntervalMs} ms; the figure is a lower bound with resolution = poll " +
                    "interval + inquiry round trip. Only the optical method (LED + 240 fps " +
                    "phone, research §7.1B) can fill commandToMotion.";
                _out.WriteLine(
                    "   command-to-motion: not measured. Position-poll lower bound " +
                    $"{camera.LatencyMs.PositionPollLowerBoundMs:0.#} ms.");
                break;
            }
        }

        var samples = new List<(int Commanded, int ReadBack)>();
        foreach (var move in moves.Where(m => m.Purpose == DerivedPurpose.Accuracy))
        {
            await MoveRawAsync(session, move.Payload, options, cancellationToken).ConfigureAwait(false);
            var read = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
            samples.Add((move.PanTarget, ToCounts(read.PanCounts, space)));
        }

        var accuracy = CalibrationMath.PositionAccuracy(samples);
        camera.LatencyMs.AbsolutePositionAccuracyCounts = accuracy.MaxAbsoluteCounts;
        camera.LatencyMs.AbsolutePositionAccuracyMeanCounts = accuracy.MeanAbsoluteCounts;
        camera.LatencyMs.AbsolutePositionAccuracySamples = accuracy.Samples;
        _out.WriteLine(
            $"   absolute position error: max {accuracy.MaxAbsoluteCounts} counts, " +
            $"mean {accuracy.MeanAbsoluteCounts:0.##} over {accuracy.Samples} moves");
    }

    /// <summary>
    /// The status is "calibrated" only when an optical command-to-motion figure has also been
    /// recorded, so a tool-only run leaves it "partial" — the tool cannot measure that delay.
    /// </summary>
    private static bool IsComplete(CameraCalibration camera) =>
        camera.Pan.CountsPerDegree is > 0 &&
        camera.Tilt.CountsPerDegree is > 0 &&
        camera.Pan.LinearAtExtremes is not null &&
        camera.Tilt.LinearAtExtremes is not null &&
        camera.Zoom.HfovDegrees.Count >= 3 &&
        camera.Speed.PanDegPerSecondWide is not null &&
        camera.Speed.PanDegPerSecondTele is not null &&
        camera.Speed.TiltDegPerSecondWide is not null &&
        camera.Speed.TiltDegPerSecondTele is not null &&
        camera.LatencyMs.CommandToMotion is not null &&
        camera.LatencyMs.AbsolutePositionAccuracyCounts is not null;

    private void ReadMount(CameraCalibration camera, RunOptions options)
    {
        if (!options.Interactive)
        {
            return;
        }

        camera.Mount.Position = Ask("Mount position (free text, e.g. back left):");
        camera.Mount.Inverted = AskBool("Is the camera mounted upside down? (y/n):");
    }

    private async Task MoveAsync(
        ViscaSession session,
        PlanStep.Move move,
        RunOptions options,
        CancellationToken cancellationToken) =>
        await MoveRawAsync(
            session,
            CalibrationPlan.PanTiltMovePayload(
                move.PanRaw, move.TiltRaw, move.PanSpeed, move.TiltSpeed),
            options,
            cancellationToken).ConfigureAwait(false);

    private async Task MoveRawAsync(
        ViscaSession session,
        byte[] payload,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        await session
            .SendMoveAsync(payload, options.MoveAcceptanceTimeout, cancellationToken)
            .ConfigureAwait(false);
        await SettleAsync(options, cancellationToken).ConfigureAwait(false);
    }

    private async Task MoveZoomAsync(
        ViscaSession session,
        int position,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        await session
            .SendMoveAsync(
                ViscaCommands.ZoomAbsolute(position),
                options.MoveAcceptanceTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        await SettleAsync(options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Watches the position until the head has stopped. The X4 Ultra does not reliably send a
    /// completion for a moving command, and a full-speed pan takes about 20 s, so a fixed delay or
    /// the completion reply is not evidence that the move finished. The observation is REST-based
    /// so it adds no VISCA datagrams to the reviewed packet plan.
    /// </summary>
    private async Task SettleAsync(RunOptions options, CancellationToken cancellationToken)
    {
        try
        {
            await MotionSettle.WaitUntilStableAsync(
                    _observe,
                    options.SettlePollInterval,
                    options.SettleStableReads,
                    options.SettleMinimum,
                    options.SettleTimeout,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            throw new ViscaFailure(
                ViscaFailureKind.Measurement,
                "camera",
                "The move did not settle, so the read-back cannot be trusted. " +
                "The camera may still be travelling or the REST position may be stale.",
                exception.Message);
        }
    }

    /// <summary>
    /// Confirms a move has stopped by reading the VISCA position inquiries until they are
    /// unchanged. The REST position was tried first, but this firmware serves it from a cache that
    /// updated only about every 3 s, which is long enough to mistake a moving head for a settled one.
    /// </summary>

    private static AxisRange RangeFrom(IReadOnlyList<StepResult> endStops, string axis, PositionSpace space)
    {
        // 1, 3 and 5 are the read-backs after the low end stop, the high end stop and the midpoint;
        // 0, 2 and 4 are the moves that produced them.
        var low = endStops[1];
        var high = endStops[3];
        var mid = endStops[5];
        return axis == "pan"
            ? new AxisRange(
                ToCounts(low.Pan ?? 0, space),
                ToCounts(mid.Pan ?? 0, space),
                ToCounts(high.Pan ?? 0, space))
            : new AxisRange(
                ToCounts(low.Tilt ?? 0, space),
                ToCounts(mid.Tilt ?? 0, space),
                ToCounts(high.Tilt ?? 0, space));
    }

    private static int ToCounts(ushort raw, PositionSpace space) =>
        space == PositionSpace.Signed ? unchecked((short)raw) : raw;

    private string? Ask(string question)
    {
        _out.Write($"   {question} ");
        var answer = _prompt(question);
        _out.WriteLine();
        return string.IsNullOrWhiteSpace(answer) ? null : answer.Trim();
    }

    private bool? AskBool(string question)
    {
        var answer = Ask(question);
        if (answer is null)
        {
            return null;
        }

        return answer.StartsWith('y') || answer.StartsWith('Y') ||
               answer.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               answer == "1";
    }

    private double? AskDouble(string question)
    {
        var answer = Ask(question);
        if (answer is null)
        {
            return null;
        }

        return double.TryParse(answer, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private void PrintDiagnosis(CameraSpec spec, NetworkProbe probe, ViscaFailure failure)
    {
        var kind = failure.Kind;
        if (kind == ViscaFailureKind.NoReply && !probe.Icmp && !probe.RestPort)
        {
            kind = ViscaFailureKind.HostUnreachable;
        }

        _error.WriteLine();
        _error.WriteLine($"FAILED {spec.Id} ({spec.Ip}): {Headline(kind)}");
        _error.WriteLine($"   ICMP: {probe.IcmpDescription}");
        _error.WriteLine($"   TCP 8080: {probe.RestDescription}");
        _error.WriteLine($"   firmware: {probe.FirmwareVersion ?? "unknown"}");
        _error.WriteLine($"   VISCA: {failure.Message}");

        var diagnosis = kind switch
        {
            ViscaFailureKind.HostUnreachable =>
                "host unreachable: nothing answered ICMP, TCP 8080 or VISCA UDP 52381. " +
                "The camera is powered off, on another VLAN/Wi-Fi, or at a different address.",
            ViscaFailureKind.NoReply =>
                "the host answered something, but never a VISCA packet. Check that UDP 52381 is " +
                "allowed both ways and that VISCA-IP is enabled on the camera.",
            ViscaFailureKind.MalformedReply =>
                "a VISCA datagram arrived but did not parse. Capture it; do not guess the reply layout.",
            ViscaFailureKind.CameraError =>
                "the camera understood the command and rejected it. Read the error code above.",
            ViscaFailureKind.Measurement =>
                "the camera replied, but this run could not produce a trustworthy number. " +
                "Nothing was guessed or written.",
            _ => "the measurement could not complete.",
        };

        _error.WriteLine($"   diagnosis: {diagnosis}");
        if (failure.Detail is not null)
        {
            _error.WriteLine($"   detail: {failure.Detail}");
        }

        _error.WriteLine(
            $"   Nothing was written for {spec.Id}. Record this as a finding, not a blocker, and re-run " +
            "when the camera is powered.");
    }

    private static string Headline(ViscaFailureKind kind) => kind switch
    {
        ViscaFailureKind.HostUnreachable => "host unreachable",
        ViscaFailureKind.NoReply => "no VISCA reply",
        ViscaFailureKind.MalformedReply => "malformed VISCA reply",
        ViscaFailureKind.CameraError => "camera rejected a command",
        ViscaFailureKind.Measurement => "measurement failed",
        ViscaFailureKind.Canceled => "cancelled",
        _ => "connection failed",
    };

    private static async Task<NetworkProbe> ProbeNetworkAsync(string ip, CancellationToken cancellationToken)
    {
        var icmp = false;
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, 1000).ConfigureAwait(false);
            icmp = reply.Status == IPStatus.Success;
        }
        catch
        {
            // ICMP being blocked is itself the finding.
        }

        var rest = false;
        string? firmware = null;
        string? restDetail = "no listener";
        try
        {
            using var tcp = new TcpClient();
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectTimeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
            await tcp.ConnectAsync(ip, 8080, connectTimeout.Token).ConfigureAwait(false);
            rest = true;
            restDetail = "accepted";

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var json = await http
                .GetStringAsync($"http://{ip}:8080/about", cancellationToken)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            foreach (var name in new[] { "FirmwareVersion", "firmwareVersion" })
            {
                if (document.RootElement.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    firmware = value.GetString();
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            restDetail = "connection timed out";
        }
        catch (Exception exception)
        {
            restDetail = rest ? $"listening, /about failed ({exception.GetType().Name})" : "no listener";
        }

        return new NetworkProbe(
            icmp,
            icmp ? "reply" : "no reply (1000 ms)",
            rest,
            restDetail,
            firmware);
    }

    private sealed record StepResult(PlanStep Step, ushort? Pan, ushort? Tilt, ushort? Zoom);

    private sealed record NetworkProbe(
        bool Icmp,
        string IcmpDescription,
        bool RestPort,
        string RestDescription,
        string? FirmwareVersion)
    {
        public static NetworkProbe Unknown { get; } =
            new(false, "not probed", false, "not probed", null);
    }
}
