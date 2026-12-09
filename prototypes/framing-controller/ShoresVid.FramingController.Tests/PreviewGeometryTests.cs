using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

// Expected values come from docs/research/follow-perception.md §1:
// the NDI proxy is 640x360 and a degree costs 0.09375 px at 60 deg wide,
// 0.0055 px at 3.5 deg tele.
public class PreviewGeometryTests
{
    [Fact]
    public void Wide_preview_maps_640_pixels_across_60_degrees()
    {
        var geometry = PreviewGeometry.Create(60.0);

        Assert.Equal(640, geometry.Width);
        Assert.Equal(360, geometry.Height);
        Assert.Equal(0.09375, geometry.DegreesPerPixelX, 9);
        Assert.Equal(0.09375, geometry.DegreesPerPixelY, 9);
        Assert.Equal(33.75, geometry.VerticalFieldOfViewDegrees, 9);
    }

    [Fact]
    public void Tele_preview_maps_640_pixels_across_3_point_5_degrees()
    {
        var geometry = PreviewGeometry.Create(3.5);

        Assert.Equal(0.00546875, geometry.DegreesPerPixelX, 9);
        Assert.Equal(1.96875, geometry.VerticalFieldOfViewDegrees, 9);
    }

    [Fact]
    public void Pixel_offset_from_centre_converts_to_a_signed_angle()
    {
        var geometry = PreviewGeometry.Create(60.0);

        // 64 px right of centre is 6 deg at wide.
        Assert.Equal(6.0, geometry.DegreesFromCentre(384), 9);
        Assert.Equal(-6.0, geometry.DegreesFromCentre(256), 9);
    }
}
