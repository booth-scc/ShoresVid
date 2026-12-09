namespace ShoresVid.FramingController;

/// <summary>
/// Maps the 640x360 NDI preview grid to angles for one zoom position, with the rectilinear (atan)
/// projection the research note requires (<c>docs/research/birddog-x4-visca.md</c> §4.3):
/// <c>f_px = (W/2) / tan(hfov/2)</c> and <c>angle(x) = atan((x - W/2) / f_px)</c>.
///
/// This deliberately departs from the "a degree costs HFOV / 640 pixels" linear factor in
/// <c>docs/research/follow-perception.md</c> §1. That factor is the frame's **average** gain; the
/// rectilinear mapping's gain is about 10 % larger at frame centre and about 17 % smaller at the
/// edge, and it is the mapping, not the average, that puts a pixel angle on a person.
///
/// <see cref="DegreesPerPixelX"/> keeps the linear factor for comparison and for rough scaling; the
/// controller converts through <see cref="DegreesFromCentre"/> and
/// <see cref="DegreesPerPixelAt"/> instead.
/// </summary>
public sealed record PreviewGeometry
{
    public const int DefaultWidth = 640;
    public const int DefaultHeight = 360;

    public static PreviewGeometry Create(
        double horizontalFieldOfViewDegrees,
        int width = DefaultWidth,
        int height = DefaultHeight)
    {
        if (horizontalFieldOfViewDegrees <= 0 || horizontalFieldOfViewDegrees >= 180)
            throw new ArgumentOutOfRangeException(nameof(horizontalFieldOfViewDegrees));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

        return new PreviewGeometry(horizontalFieldOfViewDegrees, width, height);
    }

    private PreviewGeometry(double horizontalFieldOfViewDegrees, int width, int height)
    {
        HorizontalFieldOfViewDegrees = horizontalFieldOfViewDegrees;
        Width = width;
        Height = height;
        FocalLengthPixels =
            (width / 2.0) / Math.Tan(horizontalFieldOfViewDegrees / 2 * Math.PI / 180);
    }

    public double HorizontalFieldOfViewDegrees { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>The rectilinear focal length in pixels for this zoom position.</summary>
    public double FocalLengthPixels { get; }

    /// <summary>Vertical field of view implied by the same focal length: 2·atan((H/2)/f_px).</summary>
    public double VerticalFieldOfViewDegrees =>
        2 * Math.Atan(Height / 2.0 / FocalLengthPixels) * 180 / Math.PI;

    /// <summary>The linear HFOV / width factor. The frame's average gain, for comparison only.</summary>
    public double DegreesPerPixelX => HorizontalFieldOfViewDegrees / Width;

    public double DegreesPerPixelY => VerticalFieldOfViewDegrees / Height;

    /// <summary>Signed pan angle of a pixel column, positive to the right of frame centre.</summary>
    public double DegreesFromCentre(double pixelX) =>
        Math.Atan((pixelX - Width / 2.0) / FocalLengthPixels) * 180 / Math.PI;

    /// <summary>Signed tilt angle of a pixel row, positive above frame centre.</summary>
    public double DegreesFromCentreY(double pixelY) =>
        Math.Atan((Height / 2.0 - pixelY) / FocalLengthPixels) * 180 / Math.PI;

    /// <summary>
    /// Pixel offset from centre for a pan angle: the inverse of <see cref="DegreesFromCentre"/>.
    /// The synthetic scene and the closed-loop tests project through this, so they cannot quietly use
    /// a different mapping from the one the controller reads back.
    /// </summary>
    public double PixelsFromCentre(double degrees) =>
        FocalLengthPixels * Math.Tan(degrees * Math.PI / 180);

    /// <summary>Pixel row offset from centre for a tilt angle, positive above centre.</summary>
    public double PixelsFromCentreY(double degrees) => PixelsFromCentre(degrees);

    /// <summary>
    /// The local degrees-per-pixel gain at a column: the derivative of the atan mapping. Used for the
    /// speaker's frame velocity, where a global factor would overstate motion at the edge.
    /// </summary>
    public double DegreesPerPixelAt(double pixelX)
    {
        var u = pixelX - Width / 2.0;
        var f = FocalLengthPixels;
        return f / (f * f + u * u) * 180 / Math.PI;
    }
}
