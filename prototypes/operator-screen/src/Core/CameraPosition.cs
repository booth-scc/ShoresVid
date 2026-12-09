namespace ShoresVid.Prototype.OperatorScreen.Core;

/// <summary>Pan and tilt in degrees, zoom as 0 (wide) to 1 (full tele). Not calibrated: invented for the prototype.</summary>
public readonly record struct CameraPosition(double PanDegrees, double TiltDegrees, double Zoom)
{
    public static CameraPosition Neutral { get; } = new(0, 0, 0);

    public double ZoomPercent => Math.Round(Zoom * 100);

    public CameraPosition Nudged(double panDelta, double tiltDelta) =>
        new(Clamp(PanDegrees + panDelta, -170, 170), Clamp(TiltDegrees + tiltDelta, -30, 90), Zoom);

    public CameraPosition Zoomed(double zoomDelta) =>
        this with { Zoom = Clamp(Zoom + zoomDelta, 0, 1) };

    public override string ToString() =>
        $"Pan {PanDegrees:0.0}° · Tilt {TiltDegrees:0.0}° · Zoom {ZoomPercent:0}%";

    private static double Clamp(double value, double min, double max) => Math.Min(max, Math.Max(min, value));
}
