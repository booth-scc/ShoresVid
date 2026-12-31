using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// A deterministic 640x360 BGRA Preview fixture: a simple full-length person drawn in the centre
/// on a wall-and-floor background. The checked-in YOLOX-nano detector finds the person at ~0.89
/// confidence and RTMPose-M returns COCO-17 keypoints on its crop, with no downloaded image.
/// </summary>
internal static class PersonFixtureFrame
{
    private const int Width = 640;
    private const int Height = 360;
    private const int Stride = Width * 4;

    private static readonly Lazy<byte[]> Pixels = new(BuildPixels, LazyThreadSafetyMode.ExecutionAndPublication);

    public static PreviewFrame Create(long arrivalTicks) =>
        PreviewFrame.Copy(Width, Height, Stride, NdiFourCC.Bgra, Pixels.Value, arrivalTicks);

    private static byte[] BuildPixels()
    {
        var px = new byte[Stride * Height];

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                int r, g, b;
                if (y < 300)
                {
                    var t = y / 300.0;
                    r = (int)(170 + 35 * t);
                    g = (int)(175 + 30 * t);
                    b = (int)(185 + 25 * t);
                }
                else
                {
                    var t = (y - 300) / 60.0;
                    r = (int)(95 + 25 * t);
                    g = (int)(85 + 20 * t);
                    b = (int)(75 + 15 * t);
                }

                Set(px, x, y, b, g, r);
            }
        }

        var shirt = (B: 70, G: 50, R: 40);
        var pants = (B: 45, G: 45, R: 55);
        var skin = (B: 145, G: 175, R: 215);
        var hair = (B: 25, G: 30, R: 45);

        Ellipse(px, 288, 347, 34, 12, 2, 25, 25, 25);
        Ellipse(px, 352, 347, 34, 12, 2, 25, 25, 25);
        RoundRect(px, 270, 205, 45, 145, 12, pants.B, pants.G, pants.R);
        RoundRect(px, 325, 205, 45, 145, 12, pants.B, pants.G, pants.R);
        Ellipse(px, 320, 155, 76, 88, 4, shirt.B, shirt.G, shirt.R);
        RoundRect(px, 260, 105, 120, 100, 24, shirt.B, shirt.G, shirt.R);
        RoundRect(px, 244, 110, 28, 115, 14, shirt.B, shirt.G, shirt.R);
        RoundRect(px, 368, 110, 28, 115, 14, shirt.B, shirt.G, shirt.R);
        Ellipse(px, 258, 232, 12, 14, 3, skin.B, skin.G, skin.R);
        Ellipse(px, 382, 232, 12, 14, 3, skin.B, skin.G, skin.R);
        RoundRect(px, 307, 82, 26, 30, 8, skin.B, skin.G, skin.R);
        Ellipse(px, 320, 66, 31, 38, 8, skin.B, skin.G, skin.R);
        Ellipse(px, 320, 44, 32, 20, 6, hair.B, hair.G, hair.R);
        Ellipse(px, 309, 62, 4, 3, 1, 35, 35, 35);
        Ellipse(px, 331, 62, 4, 3, 1, 35, 35, 35);
        RoundRect(px, 314, 82, 12, 3, 1, 90, 70, 110);
        return px;
    }

    private static void Set(byte[] px, int x, int y, int b, int g, int r)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            return;
        }

        var o = y * Stride + x * 4;
        px[o] = (byte)Math.Clamp(b, 0, 255);
        px[o + 1] = (byte)Math.Clamp(g, 0, 255);
        px[o + 2] = (byte)Math.Clamp(r, 0, 255);
        px[o + 3] = 255;
    }

    private static void Ellipse(byte[] px, int cx, int cy, int rx, int ry, int feather, int b, int g, int r)
    {
        for (var y = cy - ry - feather; y <= cy + ry + feather; y++)
        for (var x = cx - rx - feather; x <= cx + rx + feather; x++)
        {
            var dx = (x - cx) / (double)rx;
            var dy = (y - cy) / (double)ry;
            var d = dx * dx + dy * dy;
            var edge = 1.0 + feather / (double)Math.Min(rx, ry);
            if (d <= edge * edge)
            {
                var alpha = d <= 1 ? 1.0 : Math.Clamp((edge - Math.Sqrt(d)) / (edge - 1), 0, 1);
                Blend(px, x, y, b, g, r, alpha);
            }
        }
    }

    private static void RoundRect(byte[] px, int x0, int y0, int w, int h, int radius, int b, int g, int r)
    {
        for (var y = y0; y < y0 + h; y++)
        for (var x = x0; x < x0 + w; x++)
        {
            var dx = Math.Max(0, Math.Max(x0 + radius - x, x - (x0 + w - 1 - radius)));
            var dy = Math.Max(0, Math.Max(y0 + radius - y, y - (y0 + h - 1 - radius)));
            if (dx * dx + dy * dy <= radius * radius)
            {
                Blend(px, x, y, b, g, r, 1.0);
            }
        }
    }

    private static void Blend(byte[] px, int x, int y, int b, int g, int r, double alpha)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height || alpha <= 0)
        {
            return;
        }

        var o = y * Stride + x * 4;
        px[o] = (byte)Math.Clamp(px[o] * (1 - alpha) + b * alpha, 0, 255);
        px[o + 1] = (byte)Math.Clamp(px[o + 1] * (1 - alpha) + g * alpha, 0, 255);
        px[o + 2] = (byte)Math.Clamp(px[o + 2] * (1 - alpha) + r * alpha, 0, 255);
        px[o + 3] = 255;
    }
}
