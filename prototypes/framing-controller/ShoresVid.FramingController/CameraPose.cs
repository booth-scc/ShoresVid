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
    /// <summary>The labelled fallback when neither the operator nor the calibration file supplies a delay.</summary>
    public static readonly TimeSpan DefaultPredictionHorizon = TimeSpan.FromMilliseconds(110);

    /// <summary>
    /// How far ahead to extrapolate. **This is a budget estimate, not a measurement.** The 110 ms
    /// default is the photons-to-command estimate from
    /// <c>docs/research/follow-perception.md</c> §4 for this PC's perception stack; the camera's own
    /// command-to-motion is a separate, unmeasured quantity.
    ///
    /// Null means "decide for me": use the camera's measured <c>latencyMs.commandToMotion</c> when
    /// the calibration file has one, otherwise the labelled 110 ms estimate. Set a value to override
    /// (the overlay's slider does).
    /// </summary>
    public TimeSpan? PredictionHorizon { get; init; }

    /// <summary>
    /// The horizon actually used, and the reason: the measured figure when the calibration file has
    /// one, the labelled estimate otherwise. Printed rather than hidden.
    /// </summary>
    public (TimeSpan Horizon, string Basis) ResolvePredictionHorizon(TimeSpan? measuredCommandToMotion)
    {
        if (PredictionHorizon is { } explicitHorizon)
        {
            return (explicitHorizon, "set by the operator, not a measurement");
        }

        if (measuredCommandToMotion is { } measured)
        {
            return (measured, "measured command-to-motion from the calibration file");
        }

        return (DefaultPredictionHorizon, "budget estimate, not a measurement");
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
