using System.Diagnostics.CodeAnalysis;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Follow;

/// <summary>
/// What the controller needs to know about one Camera: angular travel limits, the zoom lens curve,
/// the mechanical speed range, the mount's tilt sign and the camera's measured command-to-motion.
/// Built through the Follow drive gate from a drivable <see cref="CameraCalibration"/>.
///
/// Counts become degrees through the declared position space and the measured home:
/// <c>degrees = (count − home) / countsPerDegree</c>, where the raw wire value is read as signed or
/// unsigned exactly as <c>mount.positionSpace</c> declares. Reading unsigned counts as if zero were
/// the centre would make half the travel unreachable. Tilt is inverted in the room frame when
/// <c>mount.inverted</c> is set, and the same sign reverses the wire rate and the measured travel.
/// </summary>
public sealed record CameraSetup
{
    public required double PanMinDegrees { get; init; }
    public required double PanMaxDegrees { get; init; }
    public required double TiltMinDegrees { get; init; }
    public required double TiltMaxDegrees { get; init; }
    public required ZoomCalibration Lens { get; init; }
    public required double PanDegPerSecondWide { get; init; }
    public required double PanDegPerSecondTele { get; init; }
    public required double TiltDegPerSecondWide { get; init; }
    public required double TiltDegPerSecondTele { get; init; }

    /// <summary>+1 upright, −1 upside down. Applied to the tilt rate on the wire, not to the pose.</summary>
    public double TiltSign { get; init; } = 1.0;

    /// <summary>
    /// The camera's measured command-to-motion delay, or null when the calibration file has none.
    /// Null is not zero: the controller then uses ADR 0005's conservative 250 ms estimated horizon.
    /// <c>positionPollLowerBoundMs</c> is never substituted here.
    /// </summary>
    public TimeSpan? CommandToMotion { get; init; }

    /// <summary>"signed" or "unsigned" as declared by the calibration file; null when unobserved.</summary>
    public string? PositionSpace { get; init; }

    /// <summary>The home count the degrees are measured from.</summary>
    public int HomePanCounts { get; init; }

    public int HomeTiltCounts { get; init; }

    public double PanCountsPerDegree { get; init; }

    public double TiltCountsPerDegree { get; init; }

    /// <summary>True when a drive-relevant value is a declared estimate rather than a measurement.</summary>
    public bool IsEstimated { get; init; }

    /// <summary>The declared estimate fields and sources in use, when <see cref="IsEstimated"/>.</summary>
    public IReadOnlyList<EstimatedGeometryField> EstimatedFields { get; init; } = [];

    public static CameraSetup FromCalibration(CameraCalibration camera)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (!camera.CanDrive)
            throw new InvalidOperationException(camera.DescribeReadiness());

        var space = camera.Mount.PositionSpace!;
        var homePan = camera.Mount.HomePanCounts!.Value;
        var homeTilt = camera.Mount.HomeTiltCounts!.Value;
        var panCountsPerDegree = camera.Pan.CountsPerDegree!.Value;
        var tiltCountsPerDegree = camera.Tilt.CountsPerDegree!.Value;

        double PanDegrees(double counts) => (counts - homePan) / panCountsPerDegree;
        double TiltDegrees(double counts) => (counts - homeTilt) / tiltCountsPerDegree;

        var tiltLow = TiltDegrees(camera.Tilt.MinCounts!.Value);
        var tiltHigh = TiltDegrees(camera.Tilt.MaxCounts!.Value);
        var inverted = camera.Mount.Inverted == true;

        // A hand-built or older CameraCalibration without the loader's delay field still gets the
        // conservative-delay estimate when command-to-motion is missing; a measured delay clears it.
        var estimatedFields = camera.EstimatedFields;
        if (camera.Latency.CommandToMotion is null &&
            !estimatedFields.Any(field =>
                string.Equals(field.Field, EstimatedFieldNames.CommandToMotion, StringComparison.Ordinal)))
        {
            estimatedFields =
            [
                .. estimatedFields,
                new EstimatedGeometryField(
                    EstimatedFieldNames.CommandToMotion,
                    ControllerOptions.ConservativeFallbackSource),
            ];
        }

        return new CameraSetup
        {
            PanMinDegrees = PanDegrees(camera.Pan.MinCounts!.Value),
            PanMaxDegrees = PanDegrees(camera.Pan.MaxCounts!.Value),
            TiltMinDegrees = inverted ? -tiltHigh : tiltLow,
            TiltMaxDegrees = inverted ? -tiltLow : tiltHigh,
            Lens = camera.Zoom,
            PanDegPerSecondWide = camera.Speed.PanDegPerSecondWide!.Value,
            PanDegPerSecondTele = camera.Speed.PanDegPerSecondTele!.Value,
            TiltDegPerSecondWide = camera.Speed.TiltDegPerSecondWide!.Value,
            TiltDegPerSecondTele = camera.Speed.TiltDegPerSecondTele!.Value,
            TiltSign = inverted ? -1.0 : 1.0,
            CommandToMotion = camera.Latency.CommandToMotion,
            PositionSpace = space,
            HomePanCounts = homePan,
            HomeTiltCounts = homeTilt,
            PanCountsPerDegree = panCountsPerDegree,
            TiltCountsPerDegree = tiltCountsPerDegree,
            IsEstimated = camera.UsesEstimatedGeometry || estimatedFields.Count > 0,
            EstimatedFields = estimatedFields,
        };
    }

    public static bool TryFromCalibration(
        CameraCalibration camera,
        [NotNullWhen(true)] out CameraSetup? setup,
        out string refusal)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (!camera.CanDrive)
        {
            setup = null;
            refusal = camera.DescribeReadiness();
            return false;
        }

        setup = FromCalibration(camera);
        refusal = string.Empty;
        return true;
    }

    public double PanDegreesFromCounts(double panCounts) =>
        (panCounts - HomePanCounts) / PanCountsPerDegree;

    public double TiltDegreesFromCounts(double tiltCounts) =>
        TiltSign * (tiltCounts - HomeTiltCounts) / TiltCountsPerDegree;

    public double PanCountsFromDegrees(double panDegrees) =>
        HomePanCounts + PanCountsForDegrees(panDegrees);

    public double TiltCountsFromDegrees(double tiltDegrees) =>
        HomeTiltCounts + TiltCountsForDegrees(tiltDegrees);

    /// <summary>Signed count delta for an angle delta (no home applied).</summary>
    public double PanCountsForDegrees(double panDegrees) => panDegrees * PanCountsPerDegree;

    /// <summary>Signed count delta for a room-frame tilt delta (inversion applied, no home applied).</summary>
    public double TiltCountsForDegrees(double tiltDegrees) =>
        tiltDegrees * TiltSign * TiltCountsPerDegree;

    public double PanDegreesFromWireCounts(ushort rawCounts) =>
        PanDegreesFromCounts(PositionCounts.FromWire(rawCounts, PositionSpace));

    public double TiltDegreesFromWireCounts(ushort rawCounts) =>
        TiltDegreesFromCounts(PositionCounts.FromWire(rawCounts, PositionSpace));

    public ushort PanWireCountsFromDegrees(double panDegrees) =>
        PositionCounts.ToWire(RoundCount(PanCountsFromDegrees(panDegrees)), PositionSpace);

    public ushort TiltWireCountsFromDegrees(double tiltDegrees) =>
        PositionCounts.ToWire(RoundCount(TiltCountsFromDegrees(tiltDegrees)), PositionSpace);

    /// <summary>The starting pose converted from a Camera's reported wire position.</summary>
    public CameraPose PoseFromPosition(CameraPosition position)
    {
        var maxZoom = Lens.MaxPosition ?? 0;
        return new CameraPose(
            PanDegreesFromWireCounts(position.PanCounts),
            TiltDegreesFromWireCounts(position.TiltCounts),
            Math.Clamp((double)position.ZoomCounts, 0, maxZoom));
    }

    public double MaxPanRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(PanDegPerSecondWide, PanDegPerSecondTele, zoomPosition);

    public double MaxTiltRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(TiltDegPerSecondWide, TiltDegPerSecondTele, zoomPosition);

    /// <summary>The camera-frame tilt rate for a room-frame demand.</summary>
    public double ToCameraTiltRate(double tiltRateDegreesPerSecond) =>
        tiltRateDegreesPerSecond * TiltSign;

    /// <summary>
    /// Linear wide→tele interpolation by zoom position. The wide end is not assumed to be position 0:
    /// research §4.2 leaves that OUTSTANDING, and an unobserved direction keeps the old 0..max
    /// assumption for layout only (such a camera is not drivable).
    /// </summary>
    private double LerpByZoom(double wide, double tele, double zoomPosition)
    {
        double t;
        if (Lens.IsDirectionKnown)
        {
            var span = Lens.TelePosition - Lens.WidePosition;
            t = span == 0 ? 0 : (zoomPosition - Lens.WidePosition) / span;
        }
        else
        {
            var max = Lens.MaxPosition ?? 0;
            t = max <= 0 ? 0 : zoomPosition / max;
        }

        t = Math.Clamp(t, 0, 1);
        return wide + (tele - wide) * t;
    }

    private static int RoundCount(double counts) =>
        (int)Math.Round(counts, MidpointRounding.AwayFromZero);
}
