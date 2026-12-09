using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController;

/// <summary>
/// What the controller needs to know about one Camera: angular travel limits, the zoom lens curve,
/// the mechanical speed range, the mount's tilt sign and the camera's measured command-to-motion.
/// Built from a <see cref="CameraCalibration"/>, so the same controller runs on the reference
/// placeholders today and on measured BirdDog numbers when the calibration file lands.
///
/// Counts become degrees through the declared position space and the measured home:
/// <c>degrees = (count − home) / countsPerDegree</c>, where <c>home</c> is the file's home count or,
/// when it is absent, the space's zero (0 for signed, 0x8000 for unsigned). Reading unsigned counts
/// as if zero were the centre would make a whole half of the travel unreachable, which is exactly the
/// mistake this conversion exists to prevent.
///
/// A placeholder setup (<see cref="IsPlaceholder"/>) is for layout and tuning only. A drive path must
/// refuse it — see <see cref="Drive.ViscaDrive"/> — because placeholders are not this camera's
/// geometry.
/// </summary>
public sealed record CameraSetup
{
    public required double PanMinDegrees { get; init; }
    public required double PanMaxDegrees { get; init; }
    public required double TiltMinDegrees { get; init; }
    public required double TiltMaxDegrees { get; init; }
    public required ZoomCalibration Lens { get; init; }
    public required double PanDegPerSecondWide { get; init; }
    public required double PanDegPerSecondTele { get; init; }
    public required double TiltDegPerSecondWide { get; init; }
    public required double TiltDegPerSecondTele { get; init; }

    /// <summary>+1 upright, −1 upside down. Applied to the tilt rate on the wire, not to the pose.</summary>
    public double TiltSign { get; init; } = 1.0;

    /// <summary>
    /// The camera's measured command-to-motion delay, or null when the calibration file has none.
    /// Null is not zero: the controller then uses the labelled preview budget alone.
    /// </summary>
    public TimeSpan? CommandToMotion { get; init; }

    /// <summary>"signed" or "unsigned" as declared by the calibration file; null when unobserved.</summary>
    public string? PositionSpace { get; init; }

    /// <summary>The home count the degrees are measured from.</summary>
    public int HomePanCounts { get; init; }

    public int HomeTiltCounts { get; init; }

    /// <summary>True when any drive-relevant number here came from the reference placeholders.</summary>
    public bool IsPlaceholder { get; init; }

    /// <summary>The measured fields this camera still lacks, empty when it can be driven.</summary>
    public IReadOnlyList<string> MissingMeasuredFields { get; init; } = [];

    public static CameraSetup FromCalibration(CameraCalibration camera)
    {
        var space = camera.Mount.PositionSpace;

        // Home is a measured count in the file's space; absent, it is the space's zero.
        var homePan = camera.Mount.HomePanCounts;
        var homeTilt = camera.Mount.HomeTiltCounts;
        if (space is not "signed" and not "unsigned")
        {
            // Unknown space: centre the range on the declared zero so the overlay can draw, and let
            // CanDrive/the drive path refuse it.
            homePan = 0;
            homeTilt = 0;
        }

        double PanDegrees(double counts) => (counts - homePan) / camera.Pan.CountsPerDegree;
        double TiltDegrees(double counts) => (counts - homeTilt) / camera.Tilt.CountsPerDegree;

        var tiltLow = TiltDegrees(camera.Tilt.MinCounts);
        var tiltHigh = TiltDegrees(camera.Tilt.MaxCounts);

        return new CameraSetup
        {
            PanMinDegrees = PanDegrees(camera.Pan.MinCounts),
            PanMaxDegrees = PanDegrees(camera.Pan.MaxCounts),
            TiltMinDegrees = camera.Mount.Inverted ? -tiltHigh : tiltLow,
            TiltMaxDegrees = camera.Mount.Inverted ? -tiltLow : tiltHigh,
            Lens = camera.Zoom,
            PanDegPerSecondWide = camera.Speed.PanDegPerSecondWide,
            PanDegPerSecondTele = camera.Speed.PanDegPerSecondTele,
            TiltDegPerSecondWide = camera.Speed.TiltDegPerSecondWide,
            TiltDegPerSecondTele = camera.Speed.TiltDegPerSecondTele,
            TiltSign = camera.Mount.Inverted ? -1.0 : 1.0,
            CommandToMotion = camera.Latency.CommandToMotion,
            PositionSpace = space,
            HomePanCounts = homePan,
            HomeTiltCounts = homeTilt,
            IsPlaceholder = camera.UsesReferenceDefaults,
            MissingMeasuredFields = camera.MissingMeasuredFields,
        };
    }

    public double MaxPanRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(PanDegPerSecondWide, PanDegPerSecondTele, zoomPosition);

    public double MaxTiltRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(TiltDegPerSecondWide, TiltDegPerSecondTele, zoomPosition);

    /// <summary>The camera-frame tilt rate for a room-frame demand.</summary>
    public double ToCameraTiltRate(double tiltRateDegreesPerSecond) =>
        tiltRateDegreesPerSecond * TiltSign;

    // SpeedByZoom is on by default on the X4 and there is no VISCA control for it, so the
    // wide-to-tele speed curve is a linear placeholder; the calibration ticket measures it.
    private double LerpByZoom(double wide, double tele, double zoomPosition)
    {
        var max = Lens.MaxPosition;
        var t = max <= 0 ? 0 : Math.Clamp(zoomPosition / max, 0, 1);
        return wide + (tele - wide) * t;
    }
}
