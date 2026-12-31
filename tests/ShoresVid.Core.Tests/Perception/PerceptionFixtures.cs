using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Perception;

internal static class PerceptionFixtures
{
    public const int Width = 640;
    public const int Height = 360;
    public const int Stride = Width * 4;
    public static readonly PersonBox PersonBox = new(200, 60, 440, 340);

    public static PreviewFrame Frame(long arrivalTicks)
    {
        var bytes = new byte[Stride * Height];
        for (var offset = 0; offset < bytes.Length; offset += 4)
        {
            bytes[offset] = 40;
            bytes[offset + 1] = 80;
            bytes[offset + 2] = 120;
            bytes[offset + 3] = 0xFF;
        }

        return PreviewFrame.Copy(Width, Height, Stride, NdiFourCC.Bgra, bytes, arrivalTicks);
    }

    public static float[] DetectionOutputForFrameBox(PersonBox box, float confidence = 0.81f)
    {
        const double scale = 416.0 / 640.0;
        const int padTop = 91;
        var inputLeft = box.Left * scale;
        var inputRight = box.Right * scale;
        var inputTop = box.Top * scale + padTop;
        var inputBottom = box.Bottom * scale + padTop;
        var cx = (inputLeft + inputRight) / 2.0;
        var cy = (inputTop + inputBottom) / 2.0;
        var w = inputRight - inputLeft;
        var h = inputBottom - inputTop;

        const int stride = 32;
        const int grid = 13;
        var gx = (int)Math.Floor(cx / stride);
        var gy = (int)Math.Floor(cy / stride);
        var anchor = 52 * 52 + 26 * 26 + gy * grid + gx;

        var raw = new float[YoloXDecoder.AnchorCount * YoloXDecoder.RowLength];
        var row = raw.AsSpan(anchor * YoloXDecoder.RowLength, YoloXDecoder.RowLength);
        row[0] = (float)(cx / stride - gx);
        row[1] = (float)(cy / stride - gy);
        row[2] = MathF.Log((float)(w / stride));
        row[3] = MathF.Log((float)(h / stride));
        row[4] = 1.0f;
        row[5] = confidence;
        return raw;
    }

    public static (float[] X, float[] Y) SimCCPeak(int cropX = 96, int cropY = 128)
    {
        var x = new float[17 * 384];
        var y = new float[17 * 512];
        for (var joint = 0; joint < 17; joint++)
        {
            x.AsSpan(joint * 384, 384).Fill(-10f);
            y.AsSpan(joint * 512, 512).Fill(-10f);
            x[joint * 384 + cropX * 2] = 12f;
            y[joint * 512 + cropY * 2] = 12f;
        }

        return (x, y);
    }

    public static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null, string? what = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(3));
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Timed out waiting for {what ?? "condition"}.");
            }

            await Task.Delay(5);
        }
    }
}
