using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Perception;

/// <summary>How a 640x360 Preview frame was letterboxed into the detector's 416x416 input.</summary>
internal readonly record struct LetterboxTransform(
    double Scale,
    int PadLeft,
    int PadTop,
    int ResizedWidth,
    int ResizedHeight,
    int SourceWidth,
    int SourceHeight)
{
    public (double X, double Y) ToSource(double inputX, double inputY) =>
        ((inputX - PadLeft) / Scale, (inputY - PadTop) / Scale);
}

/// <summary>
/// YOLOX preprocess: keep the 640x360 ratio inside 416x416, pad with 114, and lay out BGR pixel
/// values 0-255 in NCHW planes, exactly as provenance.json declares for the checked-in model.
/// </summary>
internal static class DetectionPreprocessor
{
    public const int InputSize = 416;
    public const int SourceWidth = 640;
    public const int SourceHeight = 360;
    public const float PadValue = 114f;
    public const int InputLength = 3 * InputSize * InputSize;

    public static bool TryPrepare(
        PreviewFrame frame,
        Span<float> destination,
        out LetterboxTransform transform,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (destination.Length < InputLength)
        {
            throw new ArgumentException($"Destination must hold {InputLength} floats.", nameof(destination));
        }

        transform = default;
        if (!TryValidateFrame(frame, out error))
        {
            return false;
        }

        var scale = Math.Min((double)InputSize / frame.Width, (double)InputSize / frame.Height);
        var resizedWidth = (int)Math.Round(frame.Width * scale);
        var resizedHeight = (int)Math.Round(frame.Height * scale);
        var padLeft = (InputSize - resizedWidth) / 2;
        var padTop = (InputSize - resizedHeight) / 2;
        transform = new LetterboxTransform(
            scale, padLeft, padTop, resizedWidth, resizedHeight, frame.Width, frame.Height);

        const int plane = InputSize * InputSize;
        var pixels = frame.Pixels.Span;
        var stride = frame.Stride;

        for (var y = 0; y < InputSize; y++)
        {
            var rowStart = y * InputSize;
            if (y < padTop || y >= padTop + resizedHeight)
            {
                destination.Slice(rowStart, InputSize).Fill(PadValue);
                destination.Slice(plane + rowStart, InputSize).Fill(PadValue);
                destination.Slice(2 * plane + rowStart, InputSize).Fill(PadValue);
                continue;
            }

            var sourceY = (y - padTop + 0.5) * frame.Height / resizedHeight - 0.5;
            var y0 = (int)Math.Floor(sourceY);
            var fy = (float)(sourceY - y0);
            var y1 = Math.Clamp(y0 + 1, 0, frame.Height - 1);
            y0 = Math.Clamp(y0, 0, frame.Height - 1);
            var row0 = y0 * stride;
            var row1 = y1 * stride;

            for (var x = 0; x < InputSize; x++)
            {
                if (x < padLeft || x >= padLeft + resizedWidth)
                {
                    destination[rowStart + x] = PadValue;
                    destination[plane + rowStart + x] = PadValue;
                    destination[2 * plane + rowStart + x] = PadValue;
                    continue;
                }

                var sourceX = (x - padLeft + 0.5) * frame.Width / resizedWidth - 0.5;
                var x0 = (int)Math.Floor(sourceX);
                var fx = (float)(sourceX - x0);
                var x1 = Math.Clamp(x0 + 1, 0, frame.Width - 1);
                x0 = Math.Clamp(x0, 0, frame.Width - 1);

                var offset00 = row0 + x0 * 4;
                var offset10 = row0 + x1 * 4;
                var offset01 = row1 + x0 * 4;
                var offset11 = row1 + x1 * 4;

                var b = Bilinear(pixels[offset00], pixels[offset10], pixels[offset01], pixels[offset11], fx, fy);
                var g = Bilinear(pixels[offset00 + 1], pixels[offset10 + 1], pixels[offset01 + 1], pixels[offset11 + 1], fx, fy);
                var r = Bilinear(pixels[offset00 + 2], pixels[offset10 + 2], pixels[offset01 + 2], pixels[offset11 + 2], fx, fy);

                destination[rowStart + x] = b;
                destination[plane + rowStart + x] = g;
                destination[2 * plane + rowStart + x] = r;
            }
        }

        error = null;
        return true;
    }

    internal static bool TryValidateFrame(PreviewFrame frame, out string? error)
    {
        if (frame.FourCC is not (NdiFourCC.Bgra or NdiFourCC.Bgrx))
        {
            error =
                $"Frame format {NdiVideoFormat.Tag(frame.FourCC)} is not usable for perception; " +
                "Follow expects the 640x360 BGRA/BGRX Preview.";
            return false;
        }

        if (frame.Width != SourceWidth || frame.Height != SourceHeight)
        {
            error = $"Frame geometry {frame.Width}x{frame.Height} is not the 640x360 Preview grid Follow expects.";
            return false;
        }

        error = null;
        return true;
    }

    private static float Bilinear(byte c00, byte c10, byte c01, byte c11, float fx, float fy)
    {
        var top = c00 + (c10 - c00) * fx;
        var bottom = c01 + (c11 - c01) * fx;
        return top + (bottom - top) * fy;
    }
}

/// <summary>Where the 256x192 pose crop came from in the 640x360 frame.</summary>
internal readonly record struct PoseTransform(
    double CropLeft,
    double CropTop,
    double CropWidth,
    double CropHeight,
    int OutputWidth,
    int OutputHeight)
{
    public (double X, double Y) ToFrame(double cropX, double cropY) =>
        (CropLeft + cropX * CropWidth / OutputWidth,
         CropTop + cropY * CropHeight / OutputHeight);
}

/// <summary>
/// RTMPose top-down crop: expand the detector box by 1.25, make its aspect 192:256, bilinearly
/// resize into the 256x192 input, convert BGRA/BGRX to RGB and apply the declared ImageNet
/// normalization. Pixels outside the frame are black before normalization.
/// </summary>
internal static class PosePreprocessor
{
    public const int InputWidth = 192;
    public const int InputHeight = 256;
    public const int InputLength = 3 * InputWidth * InputHeight;
    public const double BoxPadding = 1.25;
    public const double OutputAspect = (double)InputWidth / InputHeight;

    private const float MeanR = 123.675f;
    private const float MeanG = 116.28f;
    private const float MeanB = 103.53f;
    private const float StdR = 58.395f;
    private const float StdG = 57.12f;
    private const float StdB = 57.375f;

    public static bool TryPrepare(
        PreviewFrame frame,
        PersonBox box,
        Span<float> destination,
        out PoseTransform transform,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (destination.Length < InputLength)
        {
            throw new ArgumentException($"Destination must hold {InputLength} floats.", nameof(destination));
        }

        transform = default;
        if (!DetectionPreprocessor.TryValidateFrame(frame, out error))
        {
            return false;
        }

        if (!double.IsFinite(box.Left) || !double.IsFinite(box.Top) ||
            !double.IsFinite(box.Right) || !double.IsFinite(box.Bottom) ||
            box.Width <= 0 || box.Height <= 0)
        {
            error = "The person box has no usable area for a pose crop.";
            return false;
        }

        var centreX = box.CentreX;
        var centreY = box.CentreY;
        var width = box.Width * BoxPadding;
        var height = box.Height * BoxPadding;

        if (width / height < OutputAspect)
        {
            width = height * OutputAspect;
        }
        else
        {
            height = width / OutputAspect;
        }

        var cropLeft = centreX - width / 2.0;
        var cropTop = centreY - height / 2.0;
        transform = new PoseTransform(cropLeft, cropTop, width, height, InputWidth, InputHeight);

        const int plane = InputWidth * InputHeight;
        var pixels = frame.Pixels.Span;
        var stride = frame.Stride;

        for (var y = 0; y < InputHeight; y++)
        {
            var sourceY = cropTop + (y + 0.5) * height / InputHeight - 0.5;
            var y0 = (int)Math.Floor(sourceY);
            var fy = (float)(sourceY - y0);

            for (var x = 0; x < InputWidth; x++)
            {
                var sourceX = cropLeft + (x + 0.5) * width / InputWidth - 0.5;
                var x0 = (int)Math.Floor(sourceX);
                var fx = (float)(sourceX - x0);

                Sample(pixels, stride, frame.Width, frame.Height, x0, y0, fx, fy, out var b, out var g, out var r);
                var index = y * InputWidth + x;
                destination[index] = (r - MeanR) / StdR;
                destination[plane + index] = (g - MeanG) / StdG;
                destination[2 * plane + index] = (b - MeanB) / StdB;
            }
        }

        error = null;
        return true;
    }

    private static void Sample(
        ReadOnlySpan<byte> pixels,
        int stride,
        int width,
        int height,
        int x0,
        int y0,
        float fx,
        float fy,
        out float b,
        out float g,
        out float r)
    {
        var x1 = x0 + 1;
        var y1 = y0 + 1;
        var w00 = (1 - fx) * (1 - fy);
        var w10 = fx * (1 - fy);
        var w01 = (1 - fx) * fy;
        var w11 = fx * fy;

        var b00 = BlueAt(pixels, stride, width, height, x0, y0) * w00;
        var g00 = GreenAt(pixels, stride, width, height, x0, y0) * w00;
        var r00 = RedAt(pixels, stride, width, height, x0, y0) * w00;
        b = b00 + BlueAt(pixels, stride, width, height, x1, y0) * w10 +
            BlueAt(pixels, stride, width, height, x0, y1) * w01 +
            BlueAt(pixels, stride, width, height, x1, y1) * w11;
        g = g00 + GreenAt(pixels, stride, width, height, x1, y0) * w10 +
            GreenAt(pixels, stride, width, height, x0, y1) * w01 +
            GreenAt(pixels, stride, width, height, x1, y1) * w11;
        r = r00 + RedAt(pixels, stride, width, height, x1, y0) * w10 +
            RedAt(pixels, stride, width, height, x0, y1) * w01 +
            RedAt(pixels, stride, width, height, x1, y1) * w11;
    }

    private static float BlueAt(ReadOnlySpan<byte> pixels, int stride, int width, int height, int x, int y) =>
        Inside(width, height, x, y) ? pixels[y * stride + x * 4] : 0f;

    private static float GreenAt(ReadOnlySpan<byte> pixels, int stride, int width, int height, int x, int y) =>
        Inside(width, height, x, y) ? pixels[y * stride + x * 4 + 1] : 0f;

    private static float RedAt(ReadOnlySpan<byte> pixels, int stride, int width, int height, int x, int y) =>
        Inside(width, height, x, y) ? pixels[y * stride + x * 4 + 2] : 0f;

    private static bool Inside(int width, int height, int x, int y) =>
        x >= 0 && x < width && y >= 0 && y < height;
}
