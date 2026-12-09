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
    public TimeSpan MoveTimeout { get; init; } = TimeSpan.FromSeconds(12);

    public bool ProbeNetwork { get; init; } = true;
}

public sealed record RunSummary(
    int Measured,
    int Fixed,
    int Failed,
    IReadOnlyList<string> FailedIds);

/// <summary>
/// Runs the measurement session against powered cameras. Every failure is reported with the
/// evidence behind it (ICMP, TCP 8080, VISCA) and nothing is written for that camera.
/// </summary>
public sealed class CalibrationRunner
{
    private const double PanMechanicalSpanDegrees = 340;
    private const double TiltMechanicalSpanDegrees = 120;
    private const int SpeedCode = 10;

    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly Func<string, string?> _prompt;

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

        using var transport = new UdpViscaTransport(spec.Ip);
        using var session = new ViscaSession(
            spec.Ip,
            transport,
            timeout: options.InquiryTimeout,
            attempts: options.Attempts);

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
        _out.WriteLine("   reading the resting position");
        var home = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        var homeZoom = await session.ReadZoomAsync(cancellationToken).ConfigureAwait(false);

        var camera = new CameraCalibration
        {
            Id = spec.Id,
            Model = spec.Model,
            Ip = spec.Ip,
            Fixed = false,
            Status = "partial",
            Notes = CalibrationStore.Load(options.OutputPath).Cameras
                .FirstOrDefault(c => c.Id == spec.Id)?.Notes,
            Mount = new MountCalibration
            {
                HomePanCounts = home.PanCounts,
                HomeTiltCounts = home.TiltCounts,
            },
            Zoom = new ZoomCalibration
            {
                HomePosition = homeZoom,
                MaxPosition = null,
                HfovDegrees = [],
            },
            ReferenceDefaults = new ReferenceDefaults(),
        };

        _out.WriteLine(
            $"   home pan/tilt 0x{home.PanCounts:X4}/0x{home.TiltCounts:X4}, zoom 0x{homeZoom:X4}");

        ReadMount(camera, options);

        var space = await DeterminePositionSpaceAsync(session, options, cancellationToken).ConfigureAwait(false);
        camera.Mount.PositionSpace = space.ToString().ToLowerInvariant();
        _out.WriteLine($"   position space: {space.ToString().ToLowerInvariant()}");

        var extremes = await ProbeExtremesAsync(session, space, options, cancellationToken).ConfigureAwait(false);
        _out.WriteLine(
            $"   visited pan {extremes.Pan.Min}-{extremes.Pan.Max}, tilt {extremes.Tilt.Min}-{extremes.Tilt.Max}");

        camera.Pan = await MeasureAxisAsync(
            session,
            "pan",
            space,
            extremes.Pan,
            PanMechanicalSpanDegrees,
            options,
            cancellationToken).ConfigureAwait(false);
        camera.Tilt = await MeasureAxisAsync(
            session,
            "tilt",
            space,
            extremes.Tilt,
            TiltMechanicalSpanDegrees,
            options,
            cancellationToken).ConfigureAwait(false);

        _out.WriteLine(
            $"   pan {camera.Pan.CountsPerDegree:0.###} counts/deg (linear {camera.Pan.LinearAtExtremes}); " +
            $"tilt {camera.Tilt.CountsPerDegree:0.###} counts/deg (linear {camera.Tilt.LinearAtExtremes})");

        await MeasureZoomAsync(session, camera, options, cancellationToken).ConfigureAwait(false);

        if (camera.Pan.CountsPerDegree is > 0 && camera.Tilt.CountsPerDegree is > 0)
        {
            await MeasureSpeedAsync(session, camera, space, extremes, options, cancellationToken)
                .ConfigureAwait(false);
        }

        await MeasureLatencyAndAccuracyAsync(session, camera, space, extremes, options, cancellationToken)
            .ConfigureAwait(false);

        camera.Status = IsComplete(camera) ? "calibrated" : "partial";
        _out.WriteLine($"   {camera.Id}: {camera.Status}");
        return camera;
    }

    private void ReadMount(CameraCalibration camera, RunOptions options)
    {
        if (!options.Interactive)
        {
            return;
        }

        camera.Mount.Position = Ask("Mount position (free text, e.g. back left):");
        camera.Mount.Inverted = AskBool("Is the camera mounted upside down? (y/n):");
    }

    private async Task<PositionSpace> DeterminePositionSpaceAsync(
        ViscaSession session,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        await MoveRawAsync(session, 0x0000, 0x0000, options, cancellationToken).ConfigureAwait(false);
        var atZero = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        _out.WriteLine(
            $"   after 0x0000/0x0000: pan 0x{atZero.PanCounts:X4}, tilt 0x{atZero.TiltCounts:X4}");

        if (!options.Interactive)
        {
            return options.Space;
        }

        var centre = AskBool(
            "Is the head now at the mechanical centre (not an end stop)? (y/n):");
        var space = centre is true ? PositionSpace.Signed : options.Space;
        if (centre is null)
        {
            _out.WriteLine($"   no answer; keeping the configured {options.Space} space.");
            space = options.Space;
        }

        await MoveRawAsync(session, 0x8000, 0x8000, options, cancellationToken).ConfigureAwait(false);
        var atHalf = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        _out.WriteLine(
            $"   after 0x8000/0x8000: pan 0x{atHalf.PanCounts:X4}, tilt 0x{atHalf.TiltCounts:X4}");
        return space;
    }

    private async Task<Extremes> ProbeExtremesAsync(
        ViscaSession session,
        PositionSpace space,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var low = space == PositionSpace.Signed ? 0x8001 : 0x0000;
        var high = space == PositionSpace.Signed ? 0x7FFF : 0xFFFF;

        await MoveRawAsync(session, low, low, options, cancellationToken).ConfigureAwait(false);
        var atLow = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);

        await MoveRawAsync(session, high, high, options, cancellationToken).ConfigureAwait(false);
        var atHigh = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);

        var mid = space == PositionSpace.Signed ? 0x0000 : 0x8000;
        await MoveRawAsync(session, mid, mid, options, cancellationToken).ConfigureAwait(false);
        var atMid = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);

        return new Extremes(
            AxisExtremes.From(atLow.PanCounts, atHigh.PanCounts, atMid.PanCounts, space),
            AxisExtremes.From(atLow.TiltCounts, atHigh.TiltCounts, atMid.TiltCounts, space));
    }

    private async Task<AxisCalibration> MeasureAxisAsync(
        ViscaSession session,
        string axis,
        PositionSpace space,
        AxisExtremes extremes,
        double mechanicalSpanDegrees,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var halfSpan = Math.Min(
            Math.Abs(extremes.Mid - extremes.Min),
            Math.Abs(extremes.Max - extremes.Mid)) * 0.8;
        if (halfSpan < 100)
        {
            throw new ViscaFailure(
                ViscaFailureKind.Measurement,
                "camera",
                $"The {axis} read-back span is too small to calibrate " +
                $"({extremes.Min} to {extremes.Max} counts).");
        }

        var operatorSamples = new List<CountAngleSample>();
        var readBacks = new List<int>();

        for (var i = 0; i < CalibrationPlan.SweepPoints; i++)
        {
            var fraction = (i - (CalibrationPlan.SweepPoints - 1) / 2.0) /
                           ((CalibrationPlan.SweepPoints - 1) / 2.0);
            var target = extremes.Mid + (int)Math.Round(fraction * halfSpan);
            var pan = axis == "pan" ? target : extremes.Mid;
            var tilt = axis == "tilt" ? target : extremes.Mid;

            await MoveRawAsync(
                session,
                unchecked((ushort)pan),
                unchecked((ushort)tilt),
                options,
                cancellationToken).ConfigureAwait(false);
            var read = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
            var counts = space == PositionSpace.Signed
                ? (int)(axis == "pan" ? unchecked((short)read.PanCounts) : unchecked((short)read.TiltCounts))
                : (int)(axis == "pan" ? read.PanCounts : read.TiltCounts);
            readBacks.Add(counts);

            _out.WriteLine(
                $"   {axis} point {i + 1}/{CalibrationPlan.SweepPoints}: commanded {target}, " +
                $"read back {counts}");

            if (!options.Interactive)
            {
                operatorSamples.Add(new CountAngleSample(fraction * mechanicalSpanDegrees / 2, counts));
                continue;
            }

            var angle = AskDouble(
                $"Measured {axis} angle at this point in degrees (relative to home, blank to skip):");
            if (angle is not null)
            {
                operatorSamples.Add(new CountAngleSample(angle.Value, counts));
            }
        }

        var calibration = new AxisCalibration
        {
            MinCounts = Math.Min(extremes.Min, readBacks.Min()),
            MaxCounts = Math.Max(extremes.Max, readBacks.Max()),
            Samples = operatorSamples.Count,
        };

        if (options.Angles == AngleSource.Operator)
        {
            var fit = CalibrationMath.FitAxis(operatorSamples);
            if (fit is null)
            {
                throw new ViscaFailure(
                    ViscaFailureKind.Measurement,
                    "camera",
                    $"The {axis} sweep produced {operatorSamples.Count} usable angle samples; " +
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
        var span = calibration.MaxCounts.Value - calibration.MinCounts.Value;
        var midpointTolerance = Math.Max(50, span * 0.02);
        calibration.LinearAtExtremes =
            Math.Abs(extremes.Mid - (calibration.MinCounts.Value + calibration.MaxCounts.Value) / 2.0)
            <= midpointTolerance;
        _out.WriteLine(
            $"   {axis} range: {calibration.CountsPerDegree:0.###} counts/deg from " +
            $"{calibration.MinCounts}..{calibration.MaxCounts} over {mechanicalSpanDegrees} deg");
        return calibration;
    }

    private async Task MeasureZoomAsync(
        ViscaSession session,
        CameraCalibration camera,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var samples = new List<HfovSample>();
        var maxSeen = 0;
        bool? lowIsWide = null;

        for (var i = 0; i < CalibrationPlan.SweepPoints; i++)
        {
            var position = i * 0x0800;
            await MoveZoomAsync(session, position, options, cancellationToken).ConfigureAwait(false);
            var read = await session.ReadZoomAsync(cancellationToken).ConfigureAwait(false);
            maxSeen = Math.Max(maxSeen, read);
            _out.WriteLine($"   zoom point {i + 1}/{CalibrationPlan.SweepPoints}: 0x{position:X4} " +
                           $"read back 0x{read:X4}");

            if (!options.Interactive)
            {
                continue;
            }

            if (i == 0 && lowIsWide is null)
            {
                lowIsWide = AskBool("Is 0x0000 the wide end of the zoom? (y/n):");
            }

            var width = AskDouble("Visible target width at this zoom, metres (blank to skip):");
            var distance = AskDouble("Distance from camera to the target, metres (blank to skip):");
            if (width is > 0 && distance is > 0)
            {
                samples.Add(new HfovSample
                {
                    Position = read,
                    Hfov = CalibrationMath.HorizontalFieldOfViewDegrees(width.Value, distance.Value),
                });
            }
        }

        camera.Zoom.HfovDegrees = samples
            .OrderBy(s => s.Position)
            .ToList();
        camera.Zoom.MaxPosition = maxSeen;

        if (samples.Count >= 2)
        {
            var low = samples.MinBy(s => s.Position)!;
            var high = samples.MaxBy(s => s.Position)!;
            camera.Zoom.WideEnd = low.Hfov >= high.Hfov ? "low" : "high";
            _out.WriteLine(
                $"   HFOV: {low.Position} -> {low.Hfov:0.##} deg, " +
                $"{high.Position} -> {high.Hfov:0.##} deg ({samples.Count} points)");
        }
        else if (lowIsWide is not null)
        {
            camera.Zoom.WideEnd = lowIsWide.Value ? "low" : "high";
        }
    }

    private async Task MeasureSpeedAsync(
        ViscaSession session,
        CameraCalibration camera,
        PositionSpace space,
        Extremes extremes,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var wide = camera.Zoom.WideEnd switch
        {
            "low" => 0x0000,
            "high" => camera.Zoom.MaxPosition ?? 0x4000,
            _ => (int?)null,
        };
        if (wide is null)
        {
            _out.WriteLine("   speed: skipped because the wide end of the zoom was not established.");
            return;
        }

        var tele = wide == 0x0000 ? camera.Zoom.MaxPosition ?? 0x4000 : 0x0000;

        camera.Speed = new SpeedCalibration
        {
            Method = "absolute move of ~60 deg at speed code 10, timed send-to-completion " +
                     "(includes acceleration and command latency)",
            SpeedCode = SpeedCode,
            PanDegPerSecondWide = await MeasureOneSpeedAsync(
                session, pan: true, wide.Value, camera.Pan.CountsPerDegree!.Value, space, extremes,
                options, cancellationToken).ConfigureAwait(false),
            PanDegPerSecondTele = await MeasureOneSpeedAsync(
                session, pan: true, tele, camera.Pan.CountsPerDegree!.Value, space, extremes,
                options, cancellationToken).ConfigureAwait(false),
            TiltDegPerSecondWide = await MeasureOneSpeedAsync(
                session, pan: false, wide.Value, camera.Tilt.CountsPerDegree!.Value, space, extremes,
                options, cancellationToken).ConfigureAwait(false),
            TiltDegPerSecondTele = await MeasureOneSpeedAsync(
                session, pan: false, tele, camera.Tilt.CountsPerDegree!.Value, space, extremes,
                options, cancellationToken).ConfigureAwait(false),
        };

        _out.WriteLine(
            $"   speed: pan {camera.Speed.PanDegPerSecondWide:0.#}/{camera.Speed.PanDegPerSecondTele:0.#} deg/s " +
            $"(wide/tele), tilt {camera.Speed.TiltDegPerSecondWide:0.#}/{camera.Speed.TiltDegPerSecondTele:0.#}");
    }

    private async Task<double?> MeasureOneSpeedAsync(
        ViscaSession session,
        bool pan,
        int zoomPosition,
        double countsPerDegree,
        PositionSpace space,
        Extremes extremes,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        await MoveZoomAsync(session, zoomPosition, options, cancellationToken).ConfigureAwait(false);
        var home = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        var panCounts = ToCounts(home.PanCounts, space);
        var tiltCounts = ToCounts(home.TiltCounts, space);
        var axis = pan ? extremes.Pan : extremes.Tilt;
        var current = pan ? panCounts : tiltCounts;

        var wanted = (int)Math.Round(60 * countsPerDegree);
        var positiveRoom = axis.Max - current;
        var negativeRoom = current - axis.Min;
        var direction = positiveRoom >= negativeRoom ? 1 : -1;
        var room = direction > 0 ? positiveRoom : negativeRoom;
        var delta = Math.Min(wanted, room);
        if (delta < 30)
        {
            return null;
        }

        var target = current + direction * delta;
        var payload = ViscaCommands.PanTiltAbsolute(
            unchecked((short)(pan ? target : panCounts)),
            unchecked((short)(pan ? tiltCounts : target)),
            SpeedCode,
            SpeedCode);

        var stopwatch = Stopwatch.StartNew();
        var reply = await session
            .SendCommandAsync(payload, options.MoveTimeout, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();
        EnsureCompletion(reply, "speed move");

        var degrees = delta / countsPerDegree;
        return degrees / stopwatch.Elapsed.TotalSeconds;
    }

    private async Task MeasureLatencyAndAccuracyAsync(
        ViscaSession session,
        CameraCalibration camera,
        PositionSpace space,
        Extremes extremes,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        if (camera.Pan.CountsPerDegree is not > 0)
        {
            return;
        }

        var countsPerDegree = camera.Pan.CountsPerDegree.Value;
        var home = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
        var homePan = ToCounts(home.PanCounts, space);
        var homeTilt = ToCounts(home.TiltCounts, space);

        var step = Math.Max(16, (int)Math.Round(2 * countsPerDegree));
        var direction = homePan + step <= extremes.Pan.Max ? 1 : -1;
        if (direction < 0)
        {
            step = Math.Min(step, homePan - extremes.Pan.Min);
        }
        else
        {
            step = Math.Min(step, extremes.Pan.Max - homePan);
        }

        if (step >= 16)
        {
            var target = homePan + direction * step;
            var stopwatch = Stopwatch.StartNew();
            await session
                .SendWithoutWaitingAsync(
                    ViscaCommands.PanTiltAbsolute(
                        unchecked((short)target),
                        unchecked((short)homeTilt),
                        SpeedCode,
                        SpeedCode),
                    cancellationToken)
                .ConfigureAwait(false);

            while (stopwatch.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
                var position = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
                if (ToCounts(position.PanCounts, space) != homePan)
                {
                    camera.LatencyMs.CommandToMotion = stopwatch.Elapsed.TotalMilliseconds;
                    camera.LatencyMs.CommandToMotionMethod =
                        "position polling: first read-back difference from the start position " +
                        "(resolution = poll interval + inquiry round trip)";
                    camera.LatencyMs.PositionPollIntervalMs = 10;
                    _out.WriteLine(
                        $"   command-to-motion: {camera.LatencyMs.CommandToMotion:0.#} ms (position poll)");
                    break;
                }
            }
        }

        var samples = new List<(int Commanded, int ReadBack)>();
        var offsets = new[] { -2.0, -1.0, 0.0, 1.0, 2.0 };
        foreach (var degrees in offsets)
        {
            var commanded = homePan + (int)Math.Round(degrees * countsPerDegree);
            commanded = Math.Clamp(commanded, extremes.Pan.Min, extremes.Pan.Max);
            await MoveRawAsync(
                session,
                unchecked((ushort)commanded),
                unchecked((ushort)homeTilt),
                options,
                cancellationToken).ConfigureAwait(false);
            var read = await session.ReadPanTiltAsync(cancellationToken).ConfigureAwait(false);
            samples.Add((commanded, ToCounts(read.PanCounts, space)));
        }

        var accuracy = CalibrationMath.PositionAccuracy(samples);
        camera.LatencyMs.AbsolutePositionAccuracyCounts = accuracy.MaxAbsoluteCounts;
        camera.LatencyMs.AbsolutePositionAccuracyMeanCounts = accuracy.MeanAbsoluteCounts;
        camera.LatencyMs.AbsolutePositionAccuracySamples = accuracy.Samples;
        _out.WriteLine(
            $"   absolute position error: max {accuracy.MaxAbsoluteCounts} counts, " +
            $"mean {accuracy.MeanAbsoluteCounts:0.##} over {accuracy.Samples} moves");
    }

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

    private async Task MoveRawAsync(
        ViscaSession session,
        int panRaw,
        int tiltRaw,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var reply = await session
            .SendCommandAsync(
                ViscaCommands.PanTiltAbsolute(
                    unchecked((short)panRaw),
                    unchecked((short)tiltRaw),
                    10,
                    10),
                options.MoveTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        EnsureCompletion(reply, $"pan/tilt move to 0x{panRaw & 0xFFFF:X4}/0x{tiltRaw & 0xFFFF:X4}");
        await Task.Delay(150, cancellationToken).ConfigureAwait(false);
    }

    private async Task MoveZoomAsync(
        ViscaSession session,
        int position,
        RunOptions options,
        CancellationToken cancellationToken)
    {
        var reply = await session
            .SendCommandAsync(ViscaCommands.ZoomAbsolute(position), options.MoveTimeout, cancellationToken)
            .ConfigureAwait(false);
        EnsureCompletion(reply, $"zoom move to 0x{position:X4}");
        await Task.Delay(150, cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureCompletion(ViscaReply reply, string what)
    {
        switch (reply)
        {
            case ViscaReply.Completion:
                return;
            case ViscaReply.Error error:
                throw new ViscaFailure(
                    ViscaFailureKind.CameraError,
                    "camera",
                    $"The camera rejected the {what}: {error.Description}");
            default:
                throw new ViscaFailure(
                    ViscaFailureKind.Measurement,
                    "camera",
                    $"The {what} did not complete (got {reply.GetType().Name}).");
        }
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

    private sealed record AxisExtremes(int Min, int Max, int Mid)
    {
        public static AxisExtremes From(ushort lowRead, ushort highRead, ushort midRead, PositionSpace space)
        {
            var a = ToCounts(lowRead, space);
            var b = ToCounts(highRead, space);
            return new AxisExtremes(Math.Min(a, b), Math.Max(a, b), ToCounts(midRead, space));
        }
    }

    private sealed record Extremes(AxisExtremes Pan, AxisExtremes Tilt);
}
