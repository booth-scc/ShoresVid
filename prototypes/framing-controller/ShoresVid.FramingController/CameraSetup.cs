using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController;

/// <summary>
/// What the controller needs to know about one Camera: angular travel limits, the zoom lens curve,
/// the mechanical speed range, the mount's tilt sign and the camera's measured command-to-motion.
/// Built from a <see cref="CameraCalibration"/>, so the same controller runs on the reference
/// placeholders today and on measured BirdDog numbers when the calibration file lands.
///
/// A placeholder setup (<see cref="IsPlaceholder"/>) is for layout and tuning only. A drive path must
/// refuse it — see <c>ViscaDrive</c> — because placeholders are not this camera's geometry.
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
    /// Null is not zero: the controller then uses the labelled budget estimate instead.
    /// </summary>
    public TimeSpan? CommandToMotion { get; init; }

    /// <summary>True when any number here came from the reference placeholders.</summary>
    public bool IsPlaceholder { get; init; }

    /// <summary>The measured fields this camera still lacks, empty when it can be driven.</summary>
    public IReadOnlyList<string> MissingMeasuredFields { get; init; } = [];

    public static CameraSetup FromCalibration(CameraCalibration camera)
    {
        // An inverted head flips the tilt axis relative to the room, so the counts' range maps to the
        // world range with the sign reversed as well.
        var tiltLow = camera.Tilt.CountsToDegrees(camera.Tilt.MinCounts);
        var tiltHigh = camera.Tilt.CountsToDegrees(camera.Tilt.MaxCounts);

        return new CameraSetup
        {
            PanMinDegrees = camera.Pan.CountsToDegrees(camera.Pan.MinCounts),
            PanMaxDegrees = camera.Pan.CountsToDegrees(camera.Pan.MaxCounts),
            TiltMinDegrees = camera.Mount.Inverted ? -tiltHigh : tiltLow,
            TiltMaxDegrees = camera.Mount.Inverted ? -tiltLow : tiltHigh,
            Lens = camera.Zoom,
            PanDegPerSecondWide = camera.Speed.PanDegPerSecondWide,
            PanDegPerSecondTele = camera.Speed.PanDegPerSecondTele,
            TiltDegPerSecondWide = camera.Speed.TiltDegPerSecondWide,
            TiltDegPerSecondTele = camera.Speed.TiltDegPerSecondTele,
            TiltSign = camera.Mount.Inverted ? -1.0 : 1.0,
            CommandToMotion = camera.Latency.CommandToMotion,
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
