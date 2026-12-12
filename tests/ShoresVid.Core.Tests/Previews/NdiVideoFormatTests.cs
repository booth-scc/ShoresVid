using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

public class NdiVideoFormatTests
{
    [Theory]
    [InlineData(NdiFourCC.Bgra, "BGRA")]
    [InlineData(NdiFourCC.Bgrx, "BGRX")]
    [InlineData(NdiFourCC.Rgba, "RGBA")]
    [InlineData(NdiFourCC.Uyvy, "UYVY")]
    [InlineData(NdiFourCC.Pa16, "PA16")]
    public void A_known_fourcc_renders_as_its_four_ascii_characters(NdiFourCC fourCC, string expected)
    {
        Assert.Equal(expected, NdiVideoFormat.Tag(fourCC));
    }

    [Fact]
    public void The_fourcc_values_match_the_ndi_little_endian_macros()
    {
        Assert.Equal(0x41524742, (int)NdiFourCC.Bgra);
        Assert.Equal(0x59565955, (int)NdiFourCC.Uyvy);
    }

    [Fact]
    public void An_unknown_fourcc_is_reported_rather_than_guessed()
    {
        Assert.Equal("????", NdiVideoFormat.Tag(NdiFourCC.Unknown));
        Assert.Equal(0, NdiVideoFormat.BytesPerPixel(NdiFourCC.Unknown));
        Assert.False(NdiVideoFormat.IsSupported(NdiFourCC.Unknown));
    }

    [Theory]
    [InlineData(NdiFourCC.Bgra, 4)]
    [InlineData(NdiFourCC.Bgrx, 4)]
    [InlineData(NdiFourCC.Rgba, 4)]
    [InlineData(NdiFourCC.Uyvy, 2)]
    [InlineData(NdiFourCC.Uyva, 2)]
    [InlineData(NdiFourCC.Pa16, 4)]
    public void Bytes_per_pixel_comes_from_the_pixel_format(NdiFourCC fourCC, int expected)
    {
        Assert.Equal(expected, NdiVideoFormat.BytesPerPixel(fourCC));
    }

    [Fact]
    public void A_640_pixel_bgra_row_is_2560_bytes()
    {
        Assert.True(NdiVideoFormat.TryGetRowBytes(640, NdiFourCC.Bgra, out var rowBytes));
        Assert.Equal(2560, rowBytes);
    }
}

public class PreviewFrameLayoutTests
{
    [Fact]
    public void A_tightly_packed_frame_validates()
    {
        Assert.True(PreviewFrameLayout.TryValidate(640, 360, 2560, NdiFourCC.Bgra, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void A_padded_stride_is_accepted()
    {
        Assert.True(PreviewFrameLayout.TryValidate(640, 360, 4096, NdiFourCC.Bgra, out _));
    }

    [Fact]
    public void A_bottom_up_frame_has_a_negative_stride_and_is_validated_by_magnitude()
    {
        Assert.True(PreviewFrameLayout.TryValidate(640, 360, -2560, NdiFourCC.Bgra, out _));
    }

    [Fact]
    public void A_stride_narrower_than_the_row_is_rejected_with_the_numbers()
    {
        Assert.False(PreviewFrameLayout.TryValidate(641, 360, 2560, NdiFourCC.Bgra, out var error));
        Assert.Contains("2564", error);
        Assert.Contains("2560", error);
    }

    [Fact]
    public void An_unsupported_fourcc_is_rejected_by_name()
    {
        Assert.False(PreviewFrameLayout.TryValidate(640, 360, 2560, NdiFourCC.Unknown, out var error));
        Assert.Contains("FourCC", error);
    }

    [Fact]
    public void A_frame_larger_than_the_preview_limit_is_rejected_before_a_rent()
    {
        // 8192x4320 BGRA is 141 MiB: a plausible 8K full-NDI fallback, larger than any preview.
        Assert.False(PreviewFrameLayout.TryValidate(8192, 4320, 32768, NdiFourCC.Bgra, out var error));
        Assert.Contains("64 MiB", error);
    }

    [Theory]
    [InlineData(0, 360)]
    [InlineData(640, 0)]
    [InlineData(-640, 360)]
    [InlineData(640, -360)]
    public void An_empty_dimension_is_rejected(int width, int height)
    {
        Assert.False(PreviewFrameLayout.TryValidate(width, height, 2560, NdiFourCC.Bgra, out _));
    }
}
