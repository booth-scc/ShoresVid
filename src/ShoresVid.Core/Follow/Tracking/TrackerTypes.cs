namespace ShoresVid.Core.Follow;

/// <summary>
/// The point in the Preview grid the shot wants the followed person centred on: the horizontal
/// centre for the framing point's column and the Framing rule's eye line for its row. The tracker
/// takes it as input so it does not hard-code a Framing rule or Preview geometry.
/// </summary>
public readonly record struct FramingPoint(double X, double Y)
{
    public static FramingPoint FromRule(
        FramingRule rule,
        int width = PreviewGeometry.DefaultWidth,
        int height = PreviewGeometry.DefaultHeight)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

        return new FramingPoint(width / 2.0, rule.EyeLineFraction * height);
    }
}

/// <summary>The bound person's tracking state.</summary>
public enum TrackerState
{
    /// <summary>No person has been bound yet.</summary>
    Unbound,

    /// <summary>The bound person was observed on this update.</summary>
    Tracking,

    /// <summary>The bound person is missing, but still within the coasting window.</summary>
    Coasting,

    /// <summary>The bound person is absent beyond coasting; hold and wait for the same identity.</summary>
    Lost,
}

/// <summary>What one tracker update produced for the Framing controller and the Follow log.</summary>
public sealed record TrackerUpdate(
    TrackerState State,
    TargetObservation? Observation,
    int? TrackId,
    bool BecameLost = false,
    bool Reacquired = false,
    bool IdentitySwitched = false,
    bool Ambiguous = false)
{
    /// <summary>True when there is a bound person observation to steer by this tick.</summary>
    public bool HasObservation => Observation is not null;
}
