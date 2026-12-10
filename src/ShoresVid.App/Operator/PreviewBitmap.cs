using ShoresVid.Core.Previews;

namespace ShoresVid.App.Operator;

/// <summary>
/// Copies a preview frame into a BGRA8888 target one row at a time, at both strides. This is the
/// only place pixels are moved; the UI thread builds a bitmap from the result. A frame whose
/// format is not one this surface draws is refused with a reason, so the tile can show a labelled
/// placeholder instead of a black rectangle.
/// </summary>
public static class PreviewBitmap
{
    public static bool Supports(PreviewFrame frame) =>
        frame.FourCC is NdiFourCC.Bgra or NdiFourCC.Bgrx;

    public static bool TryCopy(
        PreviewFrame frame,
        Span<byte> destination,
        int destinationStride,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!Supports(frame))
        {
            error = $"Frame format {NdiVideoFormat.Tag(frame.FourCC)} cannot be drawn by this screen.";
            return false;
        }

        var rowBytes = frame.Width * 4;
        if (destinationStride < rowBytes)
        {
            error = $"The destination stride {destinationStride} is smaller than a {frame.Width}-pixel row.";
            return false;
        }

        if (destination.Length < destinationStride * frame.Height)
        {
            error = $"The destination holds {destination.Length} bytes but the frame needs " +
                    $"{destinationStride * frame.Height}.";
            return false;
        }

        for (var row = 0; row < frame.Height; row++)
        {
            frame.Row(row)[..rowBytes]
                .CopyTo(destination.Slice(row * destinationStride, rowBytes));
        }

        error = null;
        return true;
    }
}
