namespace ShoresVid.FramingController.Overlay.Picture;

/// <summary>
/// A very small BGRA rasteriser for the synthetic preview. It draws a figure, a floor
/// and a few set pieces, and nothing else — the point is to give the framing overlay a
/// picture that moves like a camera picture, not to look like a camera.
/// </summary>
internal sealed class BgraCanvas
{
    public BgraCanvas(int width, int height)
    {
        Width = width;
        Height = height;
        Stride = width * 4;
        Pixels = new byte[Stride * height];
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public byte[] Pixels { get; }

    public readonly record struct Rgb(byte R, byte G, byte B)
    {
        public static Rgb Lerp(Rgb a, Rgb b, double t) => new(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    public void Clear(Rgb color)
    {
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            Set(x, y, color);
    }

    public void FillVerticalGradient(Rgb top, Rgb bottom)
    {
        for (var y = 0; y < Height; y++)
        {
            var color = Rgb.Lerp(top, bottom, Height <= 1 ? 0 : (double)y / (Height - 1));
            for (var x = 0; x < Width; x++) Set(x, y, color);
        }
    }

    public void FillRect(double x, double y, double width, double height, Rgb color)
    {
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var x1 = (int)Math.Ceiling(x + width);
        var y1 = (int)Math.Ceiling(y + height);

        for (var py = Math.Max(0, y0); py < Math.Min(Height, y1); py++)
        for (var px = Math.Max(0, x0); px < Math.Min(Width, x1); px++)
            Set(px, py, color);
    }

    public void FillEllipse(double centreX, double centreY, double radiusX, double radiusY, Rgb color)
    {
        if (radiusX <= 0 || radiusY <= 0) return;

        var x0 = (int)Math.Floor(centreX - radiusX);
        var x1 = (int)Math.Ceiling(centreX + radiusX);
        var y0 = (int)Math.Floor(centreY - radiusY);
        var y1 = (int)Math.Ceiling(centreY + radiusY);

        for (var py = Math.Max(0, y0); py < Math.Min(Height, y1); py++)
        for (var px = Math.Max(0, x0); px < Math.Min(Width, x1); px++)
        {
            var dx = (px - centreX) / radiusX;
            var dy = (py - centreY) / radiusY;
            if (dx * dx + dy * dy <= 1) Set(px, py, color);
        }
    }

    /// <summary>Fill between two x edges that vary linearly with y — a torso or a leg.</summary>
    public void FillTaper(double top, double bottom, double topLeft, double topRight, double bottomLeft, double bottomRight, Rgb color)
    {
        var y0 = (int)Math.Floor(top);
        var y1 = (int)Math.Ceiling(bottom);
        var span = bottom - top;
        if (span <= 0) return;

        for (var py = Math.Max(0, y0); py < Math.Min(Height, y1); py++)
        {
            var t = Math.Clamp((py - top) / span, 0, 1);
            var left = topLeft + (bottomLeft - topLeft) * t;
            var right = topRight + (bottomRight - topRight) * t;
            for (var px = Math.Max(0, (int)Math.Floor(left)); px < Math.Min(Width, (int)Math.Ceiling(right)); px++)
                Set(px, py, color);
        }
    }

    private void Set(int x, int y, Rgb color)
    {
        var i = y * Stride + x * 4;
        Pixels[i + 0] = color.B;
        Pixels[i + 1] = color.G;
        Pixels[i + 2] = color.R;
        Pixels[i + 3] = 255;
    }
}
