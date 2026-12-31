using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class ZoomCalibrationTests
{
    [Fact]
    public void Zoom_angles_interpolate_between_table_samples_when_0_is_wide()
    {
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 58),
            new HfovSample(16384, 3.175),
        ])
        { WideEnd = "low" };

        Assert.Equal(58, zoom.HfovAt(0), 6);
        Assert.Equal(3.175, zoom.HfovAt(16384), 6);
        Assert.Equal(30.5875, zoom.HfovAt(8192), 6);
        Assert.Equal(0, zoom.PositionForHfov(58), 6);
        Assert.Equal(16384, zoom.PositionForHfov(3.175), 6);
        Assert.Equal(8192, zoom.PositionForHfov(30.5875), 6);
        Assert.Equal(16384, zoom.PositionForHfov(0.5), 6);   // clamps at the mechanical tele end
        Assert.Equal(0, zoom.PositionForHfov(90), 6);        // clamps at the mechanical wide end
    }

    [Fact]
    public void Zoom_interpolation_works_when_the_wide_end_is_at_the_high_position()
    {
        // Research §4.2: which end of 0..max is wide is OUTSTANDING. The table can run either way.
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 3.5),
            new HfovSample(16384, 60),
        ])
        { WideEnd = "high" };

        Assert.Equal(3.5, zoom.HfovAt(0), 6);
        Assert.Equal(60, zoom.HfovAt(16384), 6);
        Assert.Equal(16384, zoom.PositionForHfov(60), 6);
        Assert.Equal(0, zoom.PositionForHfov(3.5), 6);
        Assert.Equal(0, zoom.PositionForHfov(1), 6);       // clamps at the tele end, position 0
        Assert.Equal(16384, zoom.PositionForHfov(90), 6);  // clamps at the wide end, position max
        Assert.Equal(16384, zoom.WidePosition, 6);
        Assert.Equal(0, zoom.TelePosition, 6);
    }

    [Fact]
    public void Asking_for_a_zoom_position_without_an_observed_wide_end_is_refused()
    {
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 60),
            new HfovSample(16384, 3.5),
        ]);

        Assert.False(zoom.IsDirectionKnown);
        var error = Assert.Throws<InvalidOperationException>(() => zoom.PositionForHfov(10));
        Assert.Contains("wideEnd", error.Message);
    }

    [Fact]
    public void A_missing_zoom_maximum_is_not_read_as_a_usable_zoom_range()
    {
        var zoom = new ZoomCalibration(null,
        [
            new HfovSample(0, 60),
            new HfovSample(16384, 3.5),
        ])
        { WideEnd = "low" };

        Assert.Throws<InvalidOperationException>(() => zoom.HfovAt(100));
        Assert.Throws<InvalidOperationException>(() => zoom.TelePosition);
    }
}
