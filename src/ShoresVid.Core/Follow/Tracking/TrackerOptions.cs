namespace ShoresVid.Core.Follow;

/// <summary>
/// The identity tracker's thresholds and filter constants. The defaults are deliberate v1
/// choices (research §3's numbers and the 640x360 Preview grid), not field tuning for this rig.
/// </summary>
public sealed record TrackerOptions
{
    public static TrackerOptions Default { get; } = new();

    /// <summary>Detector score at or above which an observation is confident.</summary>
    public double MinConfidence { get; init; } = 0.35;

    /// <summary>Distance from a frame border inside which a box is partial/edge.</summary>
    public double EdgeMarginPixels { get; init; } = 2.0;

    /// <summary>Shorter boxes than this are treated as partial, not a full person.</summary>
    public double MinPersonHeightPixels { get; init; } = 16.0;

    /// <summary>Frame width used for complete/edge checks (the Preview grid).</summary>
    public int FrameWidth { get; init; } = PreviewGeometry.DefaultWidth;

    /// <summary>Frame height used for complete/edge checks (the Preview grid).</summary>
    public int FrameHeight { get; init; } = PreviewGeometry.DefaultHeight;

    /// <summary>How long the bound person's track may coast through missing observations.</summary>
    public TimeSpan CoastDuration { get; init; } = TimeSpan.FromSeconds(1.0);

    /// <summary>How long a secondary track survives without an observation.</summary>
    public TimeSpan SecondaryTrackRetention { get; init; } = TimeSpan.FromSeconds(0.5);

    /// <summary>Two boxes within this many average box heights count as an ambiguous crossing.</summary>
    public double AmbiguousProximityBoxHeights { get; init; } = 1.5;

    /// <summary>Bhattacharyya distance at or below which two torso histograms are the same identity.</summary>
    public double SameIdentityHistogramDistance { get; init; } = 0.35;

    /// <summary>Weight of the histogram distance when the motion gate is ambiguous.</summary>
    public double AppearanceWeight { get; init; } = 0.7;

    /// <summary>Minimum appearance distance spread before histograms are trusted to break a tie.</summary>
    public double AppearanceDecisiveMargin { get; init; } = 0.05;

    /// <summary>Consecutive confident observations required before an identity switch commits.</summary>
    public int ConfirmationObservations { get; init; } = 2;

    /// <summary>Weight of IoU in the motion association cost.</summary>
    public double AssociationIouWeight { get; init; } = 0.5;

    /// <summary>Weight of centre distance in the motion association cost.</summary>
    public double AssociationCentreWeight { get; init; } = 0.5;

    /// <summary>Centre distance, in box heights, where the distance cost saturates and the gate closes.</summary>
    public double AssociationCentreDistanceBoxHeights { get; init; } = 2.0;

    /// <summary>Motion cost above which a track is not associated with a detection.</summary>
    public double AssociationMaxCost { get; init; } = 0.85;

    /// <summary>Kalman acceleration process noise, in pixels^2/s^3.</summary>
    public double KalmanProcessNoise { get; init; } = 50.0;

    /// <summary>Kalman position measurement noise, in pixels^2.</summary>
    public double KalmanMeasurementNoise { get; init; } = 4.0;

    /// <summary>Initial Kalman velocity variance, in (pixels/s)^2.</summary>
    public double KalmanInitialVelocityVariance { get; init; } = 1000.0;

    /// <summary>Columns of the spatial torso grid (3x4: 3 columns, 4 rows).</summary>
    public int HistogramGridColumns { get; init; } = 3;

    /// <summary>Rows of the spatial torso grid (3x4: 3 columns, 4 rows).</summary>
    public int HistogramGridRows { get; init; } = 4;

    /// <summary>Hue bins per spatial cell.</summary>
    public int HistogramHueBins { get; init; } = 8;

    /// <summary>Saturation bins per spatial cell.</summary>
    public int HistogramSaturationBins { get; init; } = 4;

    /// <summary>Value bins per spatial cell.</summary>
    public int HistogramValueBins { get; init; } = 4;

    /// <summary>Fraction of the person box treated as torso, from the top down.</summary>
    public double HistogramTorsoHeightFraction { get; init; } = 0.6;

    /// <summary>Smallest crop width in pixels that produces a histogram.</summary>
    public int HistogramMinCropWidthPixels { get; init; } = 4;

    /// <summary>Smallest crop height in pixels that produces a histogram.</summary>
    public int HistogramMinCropHeightPixels { get; init; } = 4;
}
