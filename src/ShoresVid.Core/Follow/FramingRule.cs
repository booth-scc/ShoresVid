namespace ShoresVid.Core.Follow;

/// <summary>The three declared Shot sizes and the scale each holds.</summary>
public enum ShotSize
{
    Full,
    Waist,
    Close,
}

/// <summary>
/// The numeric definition of a shot — the composition knobs of the Framing rule: eye line, shot
/// scale, lead room, Dead zone width/height and easing rate. Fractions are of the Preview grid, so
/// the rule is resolution independent.
///
/// The defaults are the framing-controller prototype's placeholder numbers, not measured tuning for
/// this rig (ticket #4 and the Pilot judge them). <see cref="DefaultSource"/> records that so the
/// values in use can be logged and compared against the prototype's numbers.
/// </summary>
public sealed record FramingRule
{
    public const double FullShotScale = 0.45;
    public const double WaistShotScale = 0.72;
    public const double CloseShotScale = 0.95;

    public const double DefaultEyeLineFraction = 0.34;
    public const double DefaultShotScale = WaistShotScale;
    public const double DefaultLeadRoomFraction = 0.08;
    public const double DefaultDeadZoneWidthFraction = 0.14;
    public const double DefaultDeadZoneHeightFraction = 0.20;
    public const double DefaultEasingRatePerSecond = 3.0;

    public const string DefaultSource =
        "framing-controller prototype placeholder defaults; not measured tuning (ticket #4 and the Pilot)";

    public static FramingRule Default { get; } = new();

    /// <summary>Where the eye line sits, as a fraction of frame height from the top.</summary>
    public double EyeLineFraction { get; init; } = DefaultEyeLineFraction;

    /// <summary>Person height as a fraction of frame height: 0.45 full, 0.72 waist, 0.95 close.</summary>
    public double ShotScale { get; init; } = DefaultShotScale;

    /// <summary>
    /// Extra space left ahead of a moving speaker, as a fraction of frame width.
    /// Signed toward travel: walking right leaves the space on the right.
    /// </summary>
    public double LeadRoomFraction { get; init; } = DefaultLeadRoomFraction;

    /// <summary>Full width of the no-move box, as a fraction of frame width.</summary>
    public double DeadZoneWidthFraction { get; init; } = DefaultDeadZoneWidthFraction;

    /// <summary>Full height of the no-move box, as a fraction of frame height.</summary>
    public double DeadZoneHeightFraction { get; init; } = DefaultDeadZoneHeightFraction;

    /// <summary>
    /// Proportional easing gain in 1/s: the fraction of the remaining error the camera
    /// would travel per second, before the acceleration and speed limits.
    /// </summary>
    public double EasingRatePerSecond { get; init; } = DefaultEasingRatePerSecond;

    public static double ShotScaleFor(ShotSize size) => size switch
    {
        ShotSize.Full => FullShotScale,
        ShotSize.Waist => WaistShotScale,
        ShotSize.Close => CloseShotScale,
        _ => throw new ArgumentOutOfRangeException(nameof(size), size, "Unknown Shot size."),
    };

    /// <summary>A copy of this rule holding the declared scale for <paramref name="size"/>.</summary>
    public FramingRule ForShotSize(ShotSize size) => this with { ShotScale = ShotScaleFor(size) };
}
