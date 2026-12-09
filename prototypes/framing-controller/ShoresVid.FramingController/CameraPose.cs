namespace ShoresVid.FramingController;

/// <summary>
/// Where the camera is, in degrees and zoom counts. Pan is positive to the right,
/// tilt positive upward, zoom 0 at wide.
/// </summary>
public sealed record CameraPose(double PanDegrees, double TiltDegrees, double ZoomPosition)
{
    public static CameraPose Origin { get; } = new(0, 0, 0);
}

/// <summary>Knobs that are controller mechanics rather than composition.</summary>
public sealed record ControllerOptions
{
    /// <summary>
    /// How far ahead to extrapolate. Default is the measured ~110 ms photons-to-command
    /// from docs/research/follow-perception.md §4; replace it with the camera's measured
    /// command-to-motion once ticket #7 has run.
    /// </summary>
    public TimeSpan PredictionHorizon { get; init; } = TimeSpan.FromMilliseconds(110);

    /// <summary>Velocity is a least-squares slope over this much recent history.</summary>
    public TimeSpan VelocityWindow { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Rate change limit, so a correction ramps instead of stepping.</summary>
    public double AccelerationDegreesPerSecondSquared { get; init; } = 12.0;

    /// <summary>Below this the target counts as standing still and lead room returns to zero.</summary>
    public double LeadRoomMinimumSpeedDegreesPerSecond { get; init; } = 0.6;

    /// <summary>Rates below this are rendered as a stop command.</summary>
    public double StopThresholdDegreesPerSecond { get; init; } = 0.02;

    public int PreviewWidth { get; init; } = PreviewGeometry.DefaultWidth;
    public int PreviewHeight { get; init; } = PreviewGeometry.DefaultHeight;
}
