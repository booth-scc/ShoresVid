using ShoresVid.App.Operator;
using ShoresVid.Core.Previews;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// Preview rendering copies rows, never the whole buffer: NDI rows may be padded, and treating
/// the buffer as width × height × 4 shears the picture. This pins the stride copy without a
/// renderer.
/// </summary>
public class PreviewBitmapTests
{
    [Fact]
    public void Rows_are_copied_at_the_source_stride_and_written_at_the_target_stride()
    {
        // 3x2 BGRX. Source stride is 16 (4 bytes of padding per row); target stride is 12.
        var source = new byte[32];
        for (var row = 0; row < 2; row++)
        {
            for (var x = 0; x < 12; x++)
            {
                source[(row * 16) + x] = (byte)(row == 0 ? 10 + x : 100 + x);
            }
        }

        using var frame = PreviewFrame.Copy(3, 2, 16, NdiFourCC.Bgrx, source, 0);
        var target = new byte[24];

        var copied = PreviewBitmap.TryCopy(frame, target, destinationStride: 12, out var error);

        Assert.True(copied, error);
        Assert.Equal(source[..12], target[..12]);
        Assert.Equal(source[16..28], target[12..24]);
        Assert.DoesNotContain((byte)0, target);
    }

    [Fact]
    public void A_target_that_cannot_hold_a_row_is_refused_rather_than_sheared()
    {
        using var frame = PreviewFrame.Copy(3, 2, 12, NdiFourCC.Bgra, new byte[24], 0);
        var target = new byte[24];

        var copied = PreviewBitmap.TryCopy(frame, target, destinationStride: 8, out var error);

        Assert.False(copied);
        Assert.Contains("stride", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_format_the_surface_cannot_draw_is_refused_with_its_name()
    {
        using var frame = PreviewFrame.Copy(2, 2, 4, NdiFourCC.Uyvy, new byte[8], 0);
        var target = new byte[16];

        var copied = PreviewBitmap.TryCopy(frame, target, destinationStride: 8, out var error);

        Assert.False(copied);
        Assert.Contains("UYVY", error);
    }
}
