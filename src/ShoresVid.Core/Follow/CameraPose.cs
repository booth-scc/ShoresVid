namespace ShoresVid.Core.Follow;

/// <summary>
/// Where the camera is, in room-frame degrees and zoom position counts. Pan is positive to the
/// right, tilt positive upward. An inverted mount is handled when counts or commands are encoded,
/// not by flipping these angles.
/// </summary>
public sealed record CameraPose(double PanDegrees, double TiltDegrees, double ZoomPosition)
{
    public static CameraPose Origin { get; } = new(0, 0, 0);
}

/// <summary>Knobs that are controller mechanics rather than composition.</summary>
public sealed record ControllerOptions
{
    /// <summary>
    /// The Preview (glass-to-frame) latency budget, in milliseconds. **A budget estimate, not a
    /// measurement**: the NDI|HX3 ≤100 ms glass-to-glass target from
    /// <c>docs/research/follow-perception.md</c> §4, not a reading taken on this PC.
    /// </summary>
    public static readonly TimeSpan PreviewLatencyBudget = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// ADR 0005's conservative total prediction horizon when the calibration file has no optically
    /// measured <c>latencyMs.commandToMotion</c>. **An estimate**, not a measurement.
    /// </summary>
    public static readonly TimeSpan ConservativeFallbackHorizon = TimeSpan.FromMilliseconds(250);

    public static readonly TimeSpan DefaultVelocityWindow = TimeSpan.FromMilliseconds(500);

    public const double DefaultAccelerationDegreesPerSecondSquared = 12.0;
    public const double DefaultLeadRoomMinimumSpeedDegreesPerSecond = 0.6;
    public const double DefaultStopThresholdDegreesPerSecond = 0.02;

    public const string DefaultsSource = FramingRule.DefaultSource;

    public const string PreviewLatencyBudgetSource =
        "NDI|HX3 Preview glass-to-frame budget estimate (research §4); not measured on this PC";

    public const string ConservativeFallbackSource =
        "ADR 0005 conservative 250 ms total estimate; command-to-motion not measured";

    /// <summary>
    /// Explicit override for the whole prediction horizon. Null means "compose it": the Preview
    /// budget plus the camera's measured <c>latencyMs.commandToMotion</c> when one exists, or ADR
    /// 0005's 250 ms estimated total when none exists.
    /// </summary>
    public TimeSpan? PredictionHorizon { get; init; }

    /// <summary>Velocity is a least-squares slope over this much recent history.</summary>
    public TimeSpan VelocityWindow { get; init; } = DefaultVelocityWindow;

    /// <summary>Rate change limit, so a correction ramps instead of stepping.</summary>
    public double AccelerationDegreesPerSecondSquared { get; init; } =
        DefaultAccelerationDegreesPerSecondSquared;

    /// <summary>Below this the target counts as standing still and lead room returns to zero.</summary>
    public double LeadRoomMinimumSpeedDegreesPerSecond { get; init; } =
        DefaultLeadRoomMinimumSpeedDegreesPerSecond;

    /// <summary>Rates below this are rendered as an explicit stop command.</summary>
    public double StopThresholdDegreesPerSecond { get; init; } =
        DefaultStopThresholdDegreesPerSecond;

    public int PreviewWidth { get; init; } = PreviewGeometry.DefaultWidth;
    public int PreviewHeight { get; init; } = PreviewGeometry.DefaultHeight;

    /// <summary>
    /// The horizon actually used, and where each term came from.
    /// <c>latencyMs.positionPollLowerBoundMs</c> is never a term here.
    /// </summary>
    public (TimeSpan Horizon, string Basis) ResolvePredictionHorizon(TimeSpan? measuredCommandToMotion)
    {
        if (PredictionHorizon is { } explicitHorizon)
        {
            return (explicitHorizon, "set by the operator, not a measurement");
        }

        var preview = PreviewLatencyBudget.TotalMilliseconds;
        if (measuredCommandToMotion is { } measured)
        {
            var command = measured.TotalMilliseconds;
            return (
                PreviewLatencyBudget + measured,
                $"preview budget {preview:0} ms (estimate) + {command:0} ms measured command-to-motion");
        }

        return (
            ConservativeFallbackHorizon,
            $"conservative {ConservativeFallbackHorizon.TotalMilliseconds:0} ms total (estimate, ADR 0005): " +
            $"preview budget {preview:0} ms (estimate) + assumed command-to-motion; command-to-motion " +
            "not measured, and the position-poll lower bound is never used");
    }
}
