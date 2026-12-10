using System.Text;

namespace ShoresVid.Core.Previews;

/// <summary>
/// The NDI pixel formats this module knows how to copy. The values are the NDI little-endian
/// four-character macros, e.g. <c>NDIlib_FourCC_type_BGRA</c>.
/// </summary>
public enum NdiFourCC
{
    Unknown = 0,
    Bgra = 'B' | ('G' << 8) | ('R' << 16) | ('A' << 24),
    Bgrx = 'B' | ('G' << 8) | ('R' << 16) | ('X' << 24),
    Rgba = 'R' | ('G' << 8) | ('B' << 16) | ('A' << 24),
    Rgbx = 'R' | ('G' << 8) | ('B' << 16) | ('X' << 24),
    Uyvy = 'U' | ('Y' << 8) | ('V' << 16) | ('Y' << 24),
    Uyva = 'U' | ('Y' << 8) | ('V' << 16) | ('A' << 24),
    Pa16 = 'P' | ('A' << 8) | ('1' << 16) | ('6' << 24),
}

/// <summary>Names and sizes for the FourCC values that cross the capture boundary.</summary>
public static class NdiVideoFormat
{
    /// <summary>The four ASCII characters, or <c>????</c> when the value is not printable.</summary>
    public static string Tag(NdiFourCC fourCC) => Tag((int)fourCC);

    public static string Tag(int fourCC)
    {
        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = (byte)(fourCC & 0xFF);
        bytes[1] = (byte)((fourCC >> 8) & 0xFF);
        bytes[2] = (byte)((fourCC >> 16) & 0xFF);
        bytes[3] = (byte)((fourCC >> 24) & 0xFF);

        foreach (var value in bytes)
        {
            if (value < 0x20 || value > 0x7E)
            {
                return "????";
            }
        }

        return Encoding.ASCII.GetString(bytes);
    }

    /// <summary>Bytes per pixel for a packed format, or 0 when we cannot copy it confidently.</summary>
    public static int BytesPerPixel(NdiFourCC fourCC) => fourCC switch
    {
        NdiFourCC.Bgra or NdiFourCC.Bgrx or NdiFourCC.Rgba or NdiFourCC.Rgbx or NdiFourCC.Pa16 => 4,
        NdiFourCC.Uyvy or NdiFourCC.Uyva => 2,
        _ => 0,
    };

    public static bool IsSupported(NdiFourCC fourCC) => BytesPerPixel(fourCC) > 0;

    public static bool TryGetRowBytes(int width, NdiFourCC fourCC, out int rowBytes)
    {
        var bytesPerPixel = BytesPerPixel(fourCC);
        if (width <= 0 || width > PreviewFrameLayout.MaxDimension || bytesPerPixel == 0)
        {
            rowBytes = 0;
            return false;
        }

        rowBytes = checked(width * bytesPerPixel);
        return true;
    }
}

/// <summary>
/// Geometry checks for a captured frame, before a byte is copied. A sender that lies about its
/// stride would otherwise walk off its own buffer or show a sheared picture; the receiver drops
/// such a frame and counts it.
/// </summary>
public static class PreviewFrameLayout
{
    public const int MaxDimension = 16384;

    /// <summary>
    /// A preview is a proxy; even a 4K BGRA full-NDI fallback is 33 MiB. Anything larger is a
    /// sender bug or a lie, and renting it would risk the process for no picture.
    /// </summary>
    public const int MaxFrameBytes = 64 * 1024 * 1024;

    public static bool TryValidate(
        int width,
        int height,
        int stride,
        NdiFourCC fourCC,
        out string? error)
    {
        if (!NdiVideoFormat.TryGetRowBytes(width, fourCC, out var rowBytes))
        {
            error = NdiVideoFormat.IsSupported(fourCC)
                ? $"Frame dimensions {width}x{height} are not usable (each side must be 1..{MaxDimension})."
                : $"Unsupported FourCC '{NdiVideoFormat.Tag(fourCC)}'; ShoresVid can copy BGRA, BGRX, RGBA, RGBX, PA16, UYVY and UYVA.";
            return false;
        }

        if (height is <= 0 or > MaxDimension)
        {
            error = $"Frame dimensions {width}x{height} are not usable (each side must be 1..{MaxDimension}).";
            return false;
        }

        var strideBytes = stride < 0 ? -(long)stride : stride;
        if (strideBytes < rowBytes)
        {
            error =
                $"Frame stride {stride} is smaller than a {width}-pixel {NdiVideoFormat.Tag(fourCC)} row " +
                $"({rowBytes} bytes).";
            return false;
        }

        if (strideBytes * height > MaxFrameBytes)
        {
            error = $"Frame {width}x{height} at stride {stride} is larger than the {MaxFrameBytes / (1024 * 1024)} MiB preview limit.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>The positive stride and total byte count of a validated frame.</summary>
    public static (int Stride, int Length) CopyShape(int height, int stride)
    {
        var positiveStride = (int)(stride < 0 ? -(long)stride : stride);
        return (positiveStride, checked(positiveStride * height));
    }
}
