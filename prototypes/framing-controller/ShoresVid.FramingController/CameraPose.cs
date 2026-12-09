namespace ShoresVid.FramingController;

/// <summary>
/// Where the camera is, in degrees and zoom counts. Pan is positive to the right, tilt positive
/// upward, zoom 0 at wide. Angles are in the room's frame, not the camera's: an inverted mount is
/// handled when the command is encoded, not by flipping these numbers.
/// </summary>
public sealed record CameraPose(double PanDegrees, double TiltDegrees, double ZoomPosition)
{
    public static CameraPose Origin { get; } = new(0, 0, 0);
}

/// <summary>Knobs that are controller mechanics rather than composition.</summary>
public sealed record ControllerOptions
{
    /// <summary>
    /// The preview (glass-to-frame) latency budget, in milliseconds. **A budget estimate, not a
    /// measurement**: it is the NDI|HX3 ≤100 ms glass-to-glass target from
    /// <c>docs/research/follow-perception.md</c> §4, not a reading taken on this PC.
    ///
    /// The prediction horizon is this plus the camera's own command-to-motion delay, when the
    /// calibration file has one — the two are separate terms and neither replaces the other.
    /// </summary>
    public static readonly TimeSpan PreviewLatencyBudget = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Override for the whole prediction horizon. **Null means "compose it"**: the preview budget
    /// above plus the camera's measured <c>latencyMs.commandToMotion</c> when the calibration file has
    /// one. Set a value to override the composition (the overlay's slider does).
    /// </summary>
    public TimeSpan? PredictionHorizon { get; init; }

    /// <summary>
    /// The horizon actually used, and why: operator override, or the preview budget plus the measured
    /// command delay. Printed rather than hidden.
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
            PreviewLatencyBudget,
            $"preview budget {preview:0} ms (estimate); command-to-motion not measured, so it is not included");
    }

    /// <summary>Velocity is a least-squares slope over this much recent history.</summary>
    public TimeSpan VelocityWindow { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Rate change limit, so a correction ramps instead of stepping.</summary>
    public double AccelerationDegreesPerSecondSquared { get; init; } = 12.0;

    /// <summary>Below this the target counts as standing still and lead room returns to zero.</summary>
    public double LeadRoomMinimumSpeedDegreesPerSecond { get; init; } = 0.6;

    /// <summary>Rates below this are rendered as an explicit stop command.</summary>
    public double StopThresholdDegreesPerSecond { get; init; } = 0.02;

    public int PreviewWidth { get; init; } = PreviewGeometry.DefaultWidth;
    public int PreviewHeight { get; init; } = PreviewGeometry.DefaultHeight;
}
