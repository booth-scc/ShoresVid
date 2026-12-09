namespace ShoresVid.FramingController.Calibration;

/// <summary>Where the camera hangs and how it was homed; recorded by the calibration run.</summary>
public sealed record CameraMount(
    string? Position,
    bool Inverted,
    int HomePanCounts,
    int HomeTiltCounts);

/// <summary>
/// One axis in VISCA counts. Position is signed, zero at the calibrated home.
/// Degrees are <c>counts / CountsPerDegree</c>.
/// </summary>
public sealed record AxisCalibration(
    double CountsPerDegree,
    double MinCounts,
    double MaxCounts)
{
    public double CountsToDegrees(double counts) => counts / CountsPerDegree;
    public double DegreesToCounts(double degrees) => degrees * CountsPerDegree;
}

public sealed record SpeedCalibration(
    double PanDegPerSecondWide,
    double PanDegPerSecondTele,
    double TiltDegPerSecondWide,
    double TiltDegPerSecondTele);

public sealed record LatencyCalibration(
    TimeSpan CommandToMotion,
    double AbsolutePositionAccuracyCounts);

/// <summary>
/// One camera's calibrated numbers, merged with the reference defaults wherever the
/// calibration file says null. <see cref="UsesReferenceDefaults"/> is true when any
/// value came from the fallback, so the UI can say so rather than hiding it.
/// </summary>
public sealed record CameraCalibration(
    string Id,
    string? Model,
    string? Ip,
    CameraMount Mount,
    AxisCalibration Pan,
    AxisCalibration Tilt,
    ZoomCalibration Zoom,
    SpeedCalibration Speed,
    LatencyCalibration Latency,
    bool UsesReferenceDefaults)
{
    /// <summary>The Maki is a fixed box camera and can never Follow.</summary>
    public bool Fixed { get; init; }

    /// <summary>"uncalibrated", "partial", "calibrated" or "fixed", from the calibration file.</summary>
    public string? Status { get; init; }
}
