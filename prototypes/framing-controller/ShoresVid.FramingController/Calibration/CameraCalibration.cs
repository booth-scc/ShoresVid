namespace ShoresVid.FramingController.Calibration;

/// <summary>Where the camera hangs and how it was homed; recorded by the calibration run.</summary>
public sealed record CameraMount(
    string? Position,
    bool Inverted,
    int HomePanCounts,
    int HomeTiltCounts)
{
    /// <summary>"signed" or "unsigned": how the counts in this file are to be read.</summary>
    public string? PositionSpace { get; init; }
}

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

/// <summary>
/// The camera's delay figures. <paramref name="CommandToMotion"/> is null unless an optical
/// measurement exists; no position-poll figure is ever substituted for it.
/// </summary>
public sealed record LatencyCalibration(
    TimeSpan? CommandToMotion,
    double AbsolutePositionAccuracyCounts)
{
    /// <summary>A poll-resolution lower bound, carried for information only. Never the latency.</summary>
    public double? PositionPollLowerBoundMs { get; init; }
}

/// <summary>
/// One camera's calibrated numbers, merged with the reference defaults wherever the
/// calibration file says null. <see cref="UsesReferenceDefaults"/> is true when any
/// drive-relevant value came from the fallback, so the UI can say so rather than hiding it.
///
/// Placeholders are for layout and offline tuning only. <see cref="MissingMeasuredFields"/> is
/// computed from the values and from the fields the loader had to substitute — never from a list a
/// caller can leave empty — and <see cref="CanDrive"/> is the gate a drive path must check.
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

    /// <summary>
    /// Drive-relevant fields the loader had to substitute with a placeholder. Recorded at merge time
    /// because the placeholder value itself is indistinguishable from a measured one.
    /// </summary>
    public IReadOnlyList<string> FallbackFields { get; init; } = [];

    /// <summary>Every driver-relevant field that is absent, substituted or unusable.</summary>
    public IReadOnlyList<string> MissingMeasuredFields
    {
        get
        {
            var missing = new List<string>(FallbackFields);

            void Need(bool present, string name)
            {
                if (!present && !missing.Contains(name)) missing.Add(name);
            }

            Need(Pan.CountsPerDegree > 0, "pan.countsPerDegree");
            Need(Tilt.CountsPerDegree > 0, "tilt.countsPerDegree");
            Need(Zoom.MaxPosition > 0, "zoom.maxPosition");
            Need(Zoom.HfovDegrees.Count >= 2, "zoom.hfovDegrees");
            Need(Zoom.IsDirectionKnown, "zoom.wideEnd");
            Need(Speed.PanDegPerSecondWide > 0, "speed.panDegPerSecondWide");
            Need(Speed.PanDegPerSecondTele > 0, "speed.panDegPerSecondTele");
            Need(Speed.TiltDegPerSecondWide > 0, "speed.tiltDegPerSecondWide");
            Need(Speed.TiltDegPerSecondTele > 0, "speed.tiltDegPerSecondTele");
            Need(Mount.PositionSpace is "signed" or "unsigned", "mount.positionSpace");

            return missing;
        }
    }

    /// <summary>True only when the camera is a PTZ head with every drive-relevant field present.</summary>
    public bool CanDrive => !Fixed && MissingMeasuredFields.Count == 0;

    public string DescribeReadiness() => Fixed
        ? "fixed camera: no pan, tilt or zoom"
        : CanDrive
            ? "measured: safe to drive"
            : $"not measured: missing {string.Join(", ", MissingMeasuredFields)}";
}
