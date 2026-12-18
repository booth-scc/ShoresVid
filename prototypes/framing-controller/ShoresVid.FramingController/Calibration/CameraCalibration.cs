namespace ShoresVid.FramingController.Calibration;

/// <summary>
/// Where the camera hangs and how it was homed; recorded by the calibration run.
///
/// The home counts are nullable on purpose: a camera with no recorded resting position cannot be
/// turned into angles, and a hand-built calibration with the default zero must fail the drive gate
/// rather than pretend the home is the space's zero.
/// </summary>
public sealed record CameraMount(
    string? Position,
    bool Inverted,
    int? HomePanCounts,
    int? HomeTiltCounts)
{
    /// <summary>"signed" or "unsigned": how the counts in this file are to be read.</summary>
    public string? PositionSpace { get; init; }
}

/// <summary>
/// One axis in VISCA counts, in the space the file declares. The end stops are nullable for the same
/// reason as the home: absence must be detectable, not defaulted to 0/0.
/// </summary>
public sealed record AxisCalibration(
    double CountsPerDegree,
    double? MinCounts,
    double? MaxCounts);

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
/// One drive-relevant value that came from a declared estimate rather than a measurement, plus the
/// provenance text saying where the declared value came from (ADR 0005). Core mirrors this shape.
/// </summary>
public sealed record EstimatedGeometryField(string Field, string Source);

/// <summary>
/// One camera's calibrated numbers, merged with the reference defaults wherever the
/// calibration file says null. <see cref="UsesReferenceDefaults"/> is true when any
/// drive-relevant value came from the fallback, so the UI can say so rather than hiding it.
///
/// Placeholders are for layout and offline tuning only. A declared estimate (the vendor HFOV curve,
/// a speed cap) is allowed in place of a measurement, but <see cref="UsesEstimatedGeometry"/> marks
/// the camera and the UI must say "estimated" (ADR 0005). <see cref="MissingMeasuredFields"/> is
/// computed from the values themselves — including whether home and end stops are present and
/// ordered, and whether the zoom maximum is within the vendor's mechanical range — plus the fields
/// the loader had to substitute. It never trusts a caller-supplied list, so a hand-built calibration
/// with default zeros fails closed. <see cref="CanDrive"/> is the gate a drive path must check.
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
    /// True when a drive-relevant value came from a declared estimate (the vendor HFOV curve or the
    /// speed cap) rather than a measurement. The camera may still be driven, but the UI must say
    /// "estimated" (ADR 0005).
    /// </summary>
    public bool UsesEstimatedGeometry { get; init; }

    /// <summary>
    /// The declared values this camera is running on, each with its source, for display and
    /// provenance. A speed field supplied by <c>speedEstimate</c> is named
    /// <c>speedEstimate.&lt;field&gt;</c>, matching Core's loader.
    /// </summary>
    public IReadOnlyList<EstimatedGeometryField> EstimatedFields { get; init; } = [];

    /// <summary>
    /// Drive-relevant fields the loader had to substitute with a placeholder. Recorded at merge time
    /// because the placeholder value itself is indistinguishable from a measured one.
    /// </summary>
    public IReadOnlyList<string> FallbackFields { get; init; } = [];

    /// <summary>Every drive-relevant field that is absent, substituted, out of range or unusable.</summary>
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
            Need(Mount.HomePanCounts is not null, "mount.homePanCounts");
            Need(Mount.HomeTiltCounts is not null, "mount.homeTiltCounts");
            Need(Pan.MinCounts is not null, "pan.minCounts");
            Need(Pan.MaxCounts is not null, "pan.maxCounts");
            Need(
                Pan.MinCounts is not null && Pan.MaxCounts is not null && Pan.MinCounts < Pan.MaxCounts,
                "pan.travel");
            Need(Tilt.MinCounts is not null, "tilt.minCounts");
            Need(Tilt.MaxCounts is not null, "tilt.maxCounts");
            Need(
                Tilt.MinCounts is not null && Tilt.MaxCounts is not null && Tilt.MinCounts < Tilt.MaxCounts,
                "tilt.travel");
            Need(
                Zoom.MaxPosition > 0 && Zoom.MaxPosition <= ZoomCalibration.MechanicalMaxPosition,
                "zoom.maxPosition");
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
            ? UsesEstimatedGeometry
                ? $"estimated geometry: safe to drive on " +
                  string.Join(", ", EstimatedFields.Select(field => $"{field.Field} ({field.Source})"))
                : "measured: safe to drive"
            : $"not measured: missing {string.Join(", ", MissingMeasuredFields)}";
}
