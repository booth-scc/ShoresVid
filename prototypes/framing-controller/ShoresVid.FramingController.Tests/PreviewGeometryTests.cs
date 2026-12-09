using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

// Expected values come from docs/research/birddog-x4-visca.md §4.3: the rectilinear mapping is
// f_px = (W/2)/tan(hfov/2) and angle = atan((x - W/2)/f_px). That is not the linear HFOV/640 factor
// in follow-perception.md §1; the two agree nowhere exactly, and the difference is largest at the
// frame edges and in the middle of the frame.
public class PreviewGeometryTests
{
    [Fact]
    public void Wide_preview_uses_the_rectilinear_focal_length()
    {
        var geometry = PreviewGeometry.Create(60.0);

        Assert.Equal(640, geometry.Width);
        Assert.Equal(360, geometry.Height);
        Assert.Equal(320 / Math.Tan(Math.PI / 6), geometry.FocalLengthPixels, 6);

        // The vertical field of view comes from the same focal length, not from the linear ratio
        // (which would give 33.75 degrees).
        Assert.Equal(35.9834, geometry.VerticalFieldOfViewDegrees, 3);

        // The centre gain is 1/f_px, ~10 % above the HFOV/width average.
        Assert.Equal(0.1034, geometry.DegreesPerPixelAt(320), 3);
        Assert.Equal(0.09375, geometry.DegreesPerPixelX, 9);
        Assert.Equal(0.1000, geometry.DegreesPerPixelY, 3);
    }

    [Fact]
    public void Tele_preview_uses_the_rectilinear_focal_length()
    {
        var geometry = PreviewGeometry.Create(3.5);

        Assert.Equal(320 / Math.Tan(1.75 * Math.PI / 180), geometry.FocalLengthPixels, 6);
        Assert.Equal(3.5 / 640, geometry.DegreesPerPixelX, 9);
    }

    [Fact]
    public void Frame_edges_are_exactly_half_the_field_of_view()
    {
        var geometry = PreviewGeometry.Create(60.0);

        Assert.Equal(30.0, geometry.DegreesFromCentre(640), 9);
        Assert.Equal(-30.0, geometry.DegreesFromCentre(0), 9);
        Assert.Equal(geometry.VerticalFieldOfViewDegrees / 2, geometry.DegreesFromCentreY(0), 9);
        Assert.Equal(-geometry.VerticalFieldOfViewDegrees / 2, geometry.DegreesFromCentreY(360), 9);
    }

    [Fact]
    public void A_mid_frame_point_departs_from_the_linear_pixel_factor()
    {
        var geometry = PreviewGeometry.Create(60.0);

        // 160 px right of centre at 60 deg wide.
        var atanAngle = geometry.DegreesFromCentre(480);
        var linearAngle = 160 * geometry.DegreesPerPixelX;

        Assert.Equal(16.102, atanAngle, 3);
        Assert.Equal(15.0, linearAngle, 6);
        Assert.True(atanAngle - linearAngle > 1.0,
            $"the atan mapping ({atanAngle:0.000}) should exceed the linear factor ({linearAngle:0.000}) by more than a degree");
    }

    [Fact]
    public void Pixel_offset_from_centre_converts_to_a_signed_angle()
    {
        var geometry = PreviewGeometry.Create(60.0);

        Assert.True(geometry.DegreesFromCentre(384) > 0);
        Assert.Equal(-geometry.DegreesFromCentre(384), geometry.DegreesFromCentre(256), 9);
    }

    [Fact]
    public void The_local_gain_shrinks_toward_the_frame_edge()
    {
        var geometry = PreviewGeometry.Create(60.0);

        Assert.True(geometry.DegreesPerPixelAt(640) < geometry.DegreesPerPixelAt(320));
        Assert.Equal(0.0775, geometry.DegreesPerPixelAt(640), 3);
    }

    [Fact]
    public void Projecting_a_pixel_and_reading_it_back_returns_the_same_angle()
    {
        // The synthetic scene and the closed-loop tests project through PixelsFromCentre; this is the
        // guarantee that they and the controller's DegreesFromCentre are the same mapping.
        var geometry = PreviewGeometry.Create(60.0);

        foreach (var degrees in new[] { -30.0, -12.5, -1.0, 0.0, 1.0, 12.5, 30.0 })
        {
            var pixel = 320 + geometry.PixelsFromCentre(degrees);
            Assert.Equal(degrees, geometry.DegreesFromCentre(pixel), 9);
        }
    }
}
