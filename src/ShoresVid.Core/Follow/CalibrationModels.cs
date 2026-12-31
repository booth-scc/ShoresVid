namespace ShoresVid.Core.Follow;

/// <summary>
/// One drive-relevant value that came from a declared estimate rather than a measurement, plus the
/// provenance text saying where the declared value came from (ADR 0005). The screen must say
/// **estimated** whenever this list is non-empty, and the log records these fields and sources.
/// </summary>
public sealed record EstimatedGeometryField(string Field, string Source);

/// <summary>The calibration keys recorded in <see cref="CameraCalibration.EstimatedFields"/>.</summary>
internal static class EstimatedFieldNames
{
    public const string CommandToMotion = "latencyMs.commandToMotion";
}

/// <summary>
/// One source for the declared-estimate list so the calibration loader and a hand-built
/// <see cref="CameraCalibration"/> agree. With no measured command-to-motion, Follow uses and
/// records ADR 0005's conservative 250 ms estimate; a measured delay clears that estimate.
/// </summary>
internal static class EstimatedGeometryFields
{
    public static IReadOnlyList<EstimatedGeometryField> WithCommandToMotionEstimate(
        IReadOnlyList<EstimatedGeometryField> fields,
        TimeSpan? commandToMotion)
    {
        var hasDelayEstimate = fields.Any(field =>
            string.Equals(field.Field, EstimatedFieldNames.CommandToMotion, StringComparison.Ordinal));

        if (commandToMotion is not null)
        {
            return hasDelayEstimate
                ? fields
                    .Where(field => !string.Equals(
                        field.Field,
                        EstimatedFieldNames.CommandToMotion,
                        StringComparison.Ordinal))
                    .ToArray()
                : fields;
        }

        if (hasDelayEstimate)
        {
            return fields;
        }

        return
        [
            .. fields,
            new EstimatedGeometryField(
                EstimatedFieldNames.CommandToMotion,
                ControllerOptions.ConservativeFallbackSource),
        ];
    }
}

/// <summary>
/// Where the camera hangs and how it was homed; recorded by the calibration run. Every field is
/// nullable because a null in the calibration file means "not measured" and is never replaced with a
/// reference placeholder.
/// </summary>
public sealed record CameraMount(
    string? Position,
    bool? Inverted,
    int? HomePanCounts,
    int? HomeTiltCounts)
{
    /// <summary>"signed" or "unsigned": how the counts in this file are read.</summary>
    public string? PositionSpace { get; init; }
}

/// <summary>One axis in VISCA counts, in the space the file declares.</summary>
public sealed record AxisCalibration(
    double? CountsPerDegree,
    double? MinCounts,
    double? MaxCounts);

/// <summary>One axis speed in degrees per second, measured or declared.</summary>
public sealed record SpeedCalibration(
    double? PanDegPerSecondWide,
    double? PanDegPerSecondTele,
    double? TiltDegPerSecondWide,
    double? TiltDegPerSecondTele);

/// <summary>
/// The camera's delay figures. <see cref="CommandToMotion"/> is null unless an optical measurement
/// exists; <see cref="PositionPollLowerBoundMs"/> is carried for information only and is never
/// substituted for it.
/// </summary>
public sealed record LatencyCalibration(
    TimeSpan? CommandToMotion,
    double? AbsolutePositionAccuracyCounts)
{
    /// <summary>A poll-resolution lower bound, carried for information only. Never the latency.</summary>
    public double? PositionPollLowerBoundMs { get; init; }
}

/// <summary>
/// One camera's calibrated numbers. Missing measurements stay null and are named by
/// <see cref="MissingMeasuredFields"/>; a declared estimate (the vendor HFOV curve, an assumed zoom
/// direction, a speed cap, or the conservative 250 ms delay when <c>latencyMs.commandToMotion</c> is
/// null) may satisfy a drive field, but then <see cref="UsesEstimatedGeometry"/> is true, the field
/// and its source are in <see cref="EstimatedFields"/>, and the screen says **estimated** (ADR 0005).
/// <see cref="CanDrive"/> is the Follow drive gate. The Maki is fixed and never drivable.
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
    LatencyCalibration Latency)
{
    /// <summary>The Maki is a fixed box camera and can never Follow.</summary>
    public bool Fixed { get; init; }

    /// <summary>"uncalibrated", "partial", "calibrated" or "fixed", from the calibration file.</summary>
    public string? Status { get; init; }

    /// <summary>True when any drive-relevant value came from a declared estimate (ADR 0005).</summary>
    public bool UsesEstimatedGeometry { get; init; }

    /// <summary>The declared fields in use, each with its recorded source.</summary>
    public IReadOnlyList<EstimatedGeometryField> EstimatedFields { get; init; } = [];

    /// <summary>Every drive-relevant field that is absent or unusable, named by its calibration key.</summary>
    public IReadOnlyList<string> MissingMeasuredFields
    {
        get
        {
            var missing = new List<string>();

            void Need(bool present, string name)
            {
                if (!present && !missing.Contains(name)) missing.Add(name);
            }

            Need(Pan.CountsPerDegree is > 0, "pan.countsPerDegree");
            Need(Tilt.CountsPerDegree is > 0, "tilt.countsPerDegree");
            Need(Mount.Inverted is not null, "mount.inverted");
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
                Zoom.MaxPosition is > 0 and <= ZoomCalibration.MechanicalMaxPosition,
                "zoom.maxPosition");
            Need(Zoom.HfovDegrees.Count >= 2, "zoom.hfovDegrees");
            Need(Zoom.IsDirectionKnown, "zoom.wideEnd");
            Need(Speed.PanDegPerSecondWide is > 0, "speed.panDegPerSecondWide");
            Need(Speed.PanDegPerSecondTele is > 0, "speed.panDegPerSecondTele");
            Need(Speed.TiltDegPerSecondWide is > 0, "speed.tiltDegPerSecondWide");
            Need(Speed.TiltDegPerSecondTele is > 0, "speed.tiltDegPerSecondTele");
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
