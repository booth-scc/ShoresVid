using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController;

/// <summary>
/// What the controller needs to know about one Camera: angular travel limits, the zoom
/// lens curve and the mechanical speed range. Built from a <see cref="CameraCalibration"/>,
/// so the same controller runs on the reference placeholders today and on measured BirdDog
/// numbers when the calibration file lands.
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

    public static CameraSetup FromCalibration(CameraCalibration camera) => new()
    {
        PanMinDegrees = camera.Pan.CountsToDegrees(camera.Pan.MinCounts),
        PanMaxDegrees = camera.Pan.CountsToDegrees(camera.Pan.MaxCounts),
        TiltMinDegrees = camera.Tilt.CountsToDegrees(camera.Tilt.MinCounts),
        TiltMaxDegrees = camera.Tilt.CountsToDegrees(camera.Tilt.MaxCounts),
        Lens = camera.Zoom,
        PanDegPerSecondWide = camera.Speed.PanDegPerSecondWide,
        PanDegPerSecondTele = camera.Speed.PanDegPerSecondTele,
        TiltDegPerSecondWide = camera.Speed.TiltDegPerSecondWide,
        TiltDegPerSecondTele = camera.Speed.TiltDegPerSecondTele,
    };

    public double MaxPanRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(PanDegPerSecondWide, PanDegPerSecondTele, zoomPosition);

    public double MaxTiltRateDegPerSecond(double zoomPosition) =>
        LerpByZoom(TiltDegPerSecondWide, TiltDegPerSecondTele, zoomPosition);

    // SpeedByZoom is on by default on the X4 and there is no VISCA control for it, so the
    // wide-to-tele speed curve is a linear placeholder; the calibration ticket measures it.
    private double LerpByZoom(double wide, double tele, double zoomPosition)
    {
        var max = Lens.MaxPosition;
        var t = max <= 0 ? 0 : Math.Clamp(zoomPosition / max, 0, 1);
        return wide + (tele - wide) * t;
    }
}
