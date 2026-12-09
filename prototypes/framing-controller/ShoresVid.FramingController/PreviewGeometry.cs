namespace ShoresVid.FramingController;

/// <summary>
/// Maps the 640x360 NDI preview grid to angles for one zoom position.
/// The conversion is the linear small-angle one the Follow research measured
/// (docs/research/follow-perception.md §1): a degree costs <c>HFOV / 640</c> pixels.
/// The vertical field of view is taken as <c>HFOV * 360 / 640</c>, which keeps a
/// square pixel, so both axes cost the same degrees per pixel.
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
    }

    public double HorizontalFieldOfViewDegrees { get; }
    public int Width { get; }
    public int Height { get; }

    public double VerticalFieldOfViewDegrees => HorizontalFieldOfViewDegrees * Height / Width;

    public double DegreesPerPixelX => HorizontalFieldOfViewDegrees / Width;
    public double DegreesPerPixelY => VerticalFieldOfViewDegrees / Height;

    /// <summary>Signed pan angle of a pixel, positive to the right of frame centre.</summary>
    public double DegreesFromCentre(double pixelX) => (pixelX - Width / 2.0) * DegreesPerPixelX;
}
