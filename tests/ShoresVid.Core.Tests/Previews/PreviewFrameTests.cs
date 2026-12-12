using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// The proxy is 640x360 BGRA (stride 2560), but a frame must be copied by stride, not by
/// width x 4: a padded or bottom-up sender is normal. These tests use a deliberately padded
/// 4-pixel-wide frame so the padding bytes are visible.
/// </summary>
public class PreviewFrameTests
{
    private const int Width = 4;
    private const int Height = 2;
    private const int TightRow = Width * 4;
    private const int Stride = 20; // 4 bytes of padding per row

    private static byte[] PaddedSource()
    {
        var source = new byte[Stride * Height];
        source.AsSpan(0, TightRow).Fill(0x10);
        source.AsSpan(Stride, TightRow).Fill(0x20);
        source.AsSpan(TightRow, Stride - TightRow).Fill(0xEE);
        source.AsSpan(Stride + TightRow, Stride - TightRow).Fill(0xEE);
        return source;
    }

    [Fact]
    public void A_padded_stride_is_reported_and_the_padding_is_copied_verbatim()
    {
        using var frame = PreviewFrame.Copy(
            Width, Height, Stride, NdiFourCC.Bgra, PaddedSource(), arrivalTicks: 12345);

        Assert.Equal(Width, frame.Width);
        Assert.Equal(Height, frame.Height);
        Assert.Equal(Stride, frame.Stride);
        Assert.Equal(NdiFourCC.Bgra, frame.FourCC);
        Assert.Equal(12345, frame.ArrivalTicks);

        Assert.Equal(Stride * Height, frame.Pixels.Length);
        Assert.Equal(0x10, frame.Pixels.Span[0]);
        Assert.Equal(0x10, frame.Pixels.Span[TightRow - 1]);
        Assert.Equal(0x20, frame.Pixels.Span[Stride]);
        Assert.Equal(0xEE, frame.Pixels.Span[TightRow]);
    }

    [Fact]
    public void A_row_is_addressed_by_stride_not_by_width_times_bytes_per_pixel()
    {
        using var frame = PreviewFrame.Copy(
            Width, Height, Stride, NdiFourCC.Bgra, PaddedSource(), arrivalTicks: 0);

        Assert.Equal(Stride, frame.Row(0).Length);
        Assert.Equal(Stride, frame.Row(1).Length);
        Assert.Equal(0x10, frame.Row(0)[0]);
        Assert.Equal(0x20, frame.Row(1)[0]);
    }

    [Fact]
    public void A_tightly_packed_frame_copies_without_padding()
    {
        var source = new byte[TightRow * Height];
        source.AsSpan(0, TightRow).Fill(0x33);
        source.AsSpan(TightRow, TightRow).Fill(0x44);

        using var frame = PreviewFrame.Copy(
            Width, Height, TightRow, NdiFourCC.Bgra, source, arrivalTicks: 0);

        Assert.Equal(TightRow, frame.Stride);
        Assert.Equal(TightRow * Height, frame.Pixels.Length);
        Assert.Equal(0x33, frame.Pixels.Span[TightRow - 1]);
        Assert.Equal(0x44, frame.Pixels.Span[TightRow]);
    }

    [Fact]
    public unsafe void A_bottom_up_frame_is_normalised_to_top_down_rows()
    {
        // Negative stride: NDI's p_data points at the first (top) row, and row i is at
        // p_data + i * stride. Allocate the block, then point data at the top row inside it.
        var block = new byte[Stride * Height];
        block.AsSpan(Stride, TightRow).Fill(0x10); // display row 0
        block.AsSpan(0, TightRow).Fill(0x20);      // display row 1

        fixed (byte* start = block)
        {
            var data = (IntPtr)(start + Stride);

            using var frame = PreviewFrame.CopyFromPointer(
                Width, Height, -Stride, NdiFourCC.Bgra, data, arrivalTicks: 7);

            Assert.Equal(Stride, frame.Stride);
            Assert.Equal(0x10, frame.Row(0)[0]);
            Assert.Equal(0x20, frame.Row(1)[0]);
        }
    }

    [Fact]
    public void A_short_source_buffer_is_a_caller_error_not_a_partial_frame()
    {
        var source = new byte[Stride * Height - 1];

        var error = Assert.Throws<ArgumentException>(() =>
            PreviewFrame.Copy(Width, Height, Stride, NdiFourCC.Bgra, source, arrivalTicks: 0));

        Assert.Contains("40", error.Message);
    }

    [Fact]
    public void A_disposed_frame_returns_its_buffer_and_stops_serving_pixels()
    {
        var frame = PreviewFrame.Copy(
            Width, Height, Stride, NdiFourCC.Bgra, PaddedSource(), arrivalTicks: 0);

        frame.Dispose();
        frame.Dispose(); // idempotent: a double dispose must not double-return to the pool

        Assert.Throws<ObjectDisposedException>(() => { _ = frame.Pixels; });
    }
}
