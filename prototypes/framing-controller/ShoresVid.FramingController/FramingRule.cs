namespace ShoresVid.FramingController;

/// <summary>
/// The numeric definition of a shot — the composition knobs the volunteer can tune:
/// eye line, shot scale, lead room, dead-zone width/height, easing rate.
/// Fractions are of the preview grid, so the rule is resolution independent.
/// </summary>
public sealed record FramingRule
{
    public static FramingRule Default { get; } = new();

    /// <summary>Where the eye line sits, as a fraction of frame height from the top.</summary>
    public double EyeLineFraction { get; init; } = 0.34;

    /// <summary>Person height as a fraction of frame height: 0.45 full, 0.72 waist, 0.95 close.</summary>
    public double ShotScale { get; init; } = 0.72;

    /// <summary>
    /// Extra space left ahead of a moving speaker, as a fraction of frame width.
    /// Signed toward travel: walking right leaves the space on the right.
    /// </summary>
    public double LeadRoomFraction { get; init; } = 0.08;

    /// <summary>Full width of the no-move box, as a fraction of frame width.</summary>
    public double DeadZoneWidthFraction { get; init; } = 0.14;

    /// <summary>Full height of the no-move box, as a fraction of frame height.</summary>
    public double DeadZoneHeightFraction { get; init; } = 0.20;

    /// <summary>
    /// Proportional easing gain in 1/s: the fraction of the remaining error the camera
    /// would travel per second, before the acceleration and speed limits.
    /// </summary>
    public double EasingRatePerSecond { get; init; } = 3.0;
}
