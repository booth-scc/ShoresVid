namespace ShoresVid.Calibration.Calibration;

public readonly record struct CountAngleSample(double AngleDegrees, int Counts);

public sealed record AngleResidual(double AngleDegrees, int Counts, double ResidualDegrees);

public sealed record AxisFit(
    double CountsPerDegree,
    double InterceptCounts,
    double MaxResidualDegrees,
    double RmsResidualDegrees,
    bool IsLinear,
    IReadOnlyList<AngleResidual> Residuals,
    int SampleCount);

public sealed record PositionAccuracy(double MeanAbsoluteCounts, int MaxAbsoluteCounts, int Samples);

/// <summary>One axis's mechanical speed, with the travel and interval it was averaged over.</summary>
public sealed record MeasuredSpeed(double DegreesPerSecond, double TravelDegrees, TimeSpan Elapsed);

/// <summary>
/// The derived quantities calibration exists to produce. Every function here is a pure
/// transformation of read-backs and operator-measured angles, so the arithmetic can be checked
/// without a camera.
/// </summary>
public static class CalibrationMath
{
    /// <summary>Runbook threshold: a fit whose worst residual exceeds half a degree needs a lookup table.</summary>
    public const double LinearResidualThresholdDegrees = 0.5;

    /// <summary>
    /// Least-squares fit of counts against operator-measured angle. The slope is counts per
    /// degree; residuals are reported in degrees so linearity can be judged in the units Follow
    /// cares about.
    /// </summary>
    public static AxisFit? FitAxis(
        IReadOnlyList<CountAngleSample> samples,
        double linearThresholdDegrees = LinearResidualThresholdDegrees)
    {
        if (samples.Count < 2 || samples.Select(s => s.AngleDegrees).Distinct().Count() < 2)
        {
            return null;
        }

        var n = samples.Count;
        var sumX = samples.Sum(s => s.AngleDegrees);
        var sumY = samples.Sum(s => (double)s.Counts);
        var sumXy = samples.Sum(s => s.AngleDegrees * s.Counts);
        var sumXx = samples.Sum(s => s.AngleDegrees * s.AngleDegrees);

        var denominator = n * sumXx - sumX * sumX;
        if (Math.Abs(denominator) < double.Epsilon)
        {
            return null;
        }

        var countsPerDegree = (n * sumXy - sumX * sumY) / denominator;
        if (!double.IsFinite(countsPerDegree) || countsPerDegree <= 0)
        {
            return null;
        }

        var intercept = (sumY - countsPerDegree * sumX) / n;
        var residuals = samples
            .Select(s => new AngleResidual(
                s.AngleDegrees,
                s.Counts,
                (s.Counts - (countsPerDegree * s.AngleDegrees + intercept)) / countsPerDegree))
            .ToArray();

        var maxResidual = residuals.Max(r => Math.Abs(r.ResidualDegrees));
        var rms = Math.Sqrt(residuals.Average(r => r.ResidualDegrees * r.ResidualDegrees));

        return new AxisFit(
            countsPerDegree,
            intercept,
            maxResidual,
            rms,
            maxResidual <= linearThresholdDegrees,
            residuals,
            n);
    }

    /// <summary>
    /// Counts per degree from the visited mechanical end stops: the read-back span divided by
    /// the documented mechanical travel. Assumes the encoder is linear across that travel.
    /// </summary>
    public static double CountsPerDegreeFromRange(
        int minCounts,
        int maxCounts,
        double mechanicalSpanDegrees)
    {
        if (maxCounts <= minCounts)
        {
            throw new ArgumentException("Maximum count must exceed minimum count.", nameof(maxCounts));
        }

        if (mechanicalSpanDegrees <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mechanicalSpanDegrees));
        }

        return (maxCounts - minCounts) / mechanicalSpanDegrees;
    }

    /// <summary>Rectilinear horizontal angle of view from a measured width at a measured distance.</summary>
    public static double HorizontalFieldOfViewDegrees(double visibleWidthMetres, double distanceMetres)
    {
        if (visibleWidthMetres <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(visibleWidthMetres));
        }

        if (distanceMetres <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(distanceMetres));
        }

        return 2 * Math.Atan(visibleWidthMetres / (2 * distanceMetres)) * (180 / Math.PI);
    }

    /// <summary>Average angular speed over a measured interval.</summary>
    public static double DegreesPerSecond(
        int startCounts,
        int endCounts,
        double countsPerDegree,
        TimeSpan elapsed)
    {
        if (countsPerDegree <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(countsPerDegree));
        }

        if (elapsed <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        }

        return Math.Abs(endCounts - startCounts) / countsPerDegree / elapsed.TotalSeconds;
    }

    /// <summary>
    /// A speed measurement is latency-dominated below this travel: the command delay and the
    /// acceleration ramp are a fixed cost, so a short move mostly measures them, not the rate.
    /// </summary>
    public const double MinimumSpeedTravelDegrees = 20.0;

    /// <summary>
    /// Below this elapsed time the fixed costs (command latency, acceleration) dominate too much
    /// for the average to describe the mechanical speed.
    /// </summary>
    public static readonly TimeSpan MinimumSpeedElapsed = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Angular speed from the read-backs either side of a move, or null when the move was too short
    /// (in angle or in time) to be separated from command latency and acceleration.
    /// </summary>
    public static MeasuredSpeed? SpeedFromReadBacks(
        int startCounts,
        int endCounts,
        double countsPerDegree,
        TimeSpan elapsed)
    {
        var travelDegrees = Math.Abs(endCounts - startCounts) / countsPerDegree;
        if (travelDegrees < MinimumSpeedTravelDegrees || elapsed < MinimumSpeedElapsed)
        {
            return null;
        }

        return new MeasuredSpeed(
            DegreesPerSecond(startCounts, endCounts, countsPerDegree, elapsed),
            travelDegrees,
            elapsed);
    }

    public static PositionAccuracy PositionAccuracy(
        IReadOnlyCollection<(int Commanded, int ReadBack)> samples)
    {
        if (samples.Count == 0)
        {
            throw new ArgumentException("At least one sample is required.", nameof(samples));
        }

        var errors = samples.Select(s => Math.Abs(s.ReadBack - s.Commanded)).ToArray();
        return new PositionAccuracy(errors.Average(), errors.Max(), errors.Length);
    }
}
