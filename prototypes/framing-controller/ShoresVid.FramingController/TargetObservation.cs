namespace ShoresVid.FramingController;

/// <summary>
/// One person found in one preview frame, in 640x360 pixel coordinates.
/// The tracker supplies the box; the pose model supplies the eye keypoint when it has
/// one. <see cref="EyeY"/> falls back to a head-top estimate so the controller works
/// with a box alone.
/// </summary>
public sealed record TargetObservation(
    double CentreX,
    double TopY,
    double BottomY,
    double? EyeY = null,
    double Confidence = 1.0)
{
    /// <summary>Head-top to feet, in pixels.</summary>
    public double Height => BottomY - TopY;

    /// <summary>Eye-line pixel row. Falls back to 10% below the top of the head box.</summary>
    public double EyeLineY => EyeY ?? TopY + 0.10 * Height;
}
