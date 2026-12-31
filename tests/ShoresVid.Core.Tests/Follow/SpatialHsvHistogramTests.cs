using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: the pure <see cref="SpatialHsvHistogram"/> helper the tracker uses as the appearance
/// tie-breaker. These tests pin the 3x4 spatial torso crop, normalisation and Bhattacharyya
/// distance on deterministic BGRA frames.
/// </summary>
public class SpatialHsvHistogramTests
{
    private static SpatialHsvHistogram? Compute(byte[] frame, PersonBox box) =>
        SpatialHsvHistogram.Compute(
            frame, TrackerTestScene.Stride, TrackerTestScene.Width, TrackerTestScene.Height, box);

    [Fact]
    public void The_same_torso_colour_at_two_positions_has_zero_distance()
    {
        var red = TrackerTestScene.Red;
        var frameA = TrackerTestScene.Frame(
            (new PersonBox(100, 100, 135, 200), red));
        var frameB = TrackerTestScene.Frame(
            (new PersonBox(400, 50, 440, 170), red));

        var a = Compute(frameA, new PersonBox(100, 100, 135, 200));
        var b = Compute(frameB, new PersonBox(400, 50, 440, 170));

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(0, a!.DistanceTo(b!), 9);
    }

    [Fact]
    public void Distinct_torso_colours_have_a_clear_bhattacharyya_distance()
    {
        var red = new PersonBox(100, 100, 135, 200);
        var blue = new PersonBox(300, 100, 335, 200);
        var frame = TrackerTestScene.Frame(
            (red, TrackerTestScene.Red),
            (blue, TrackerTestScene.Blue));

        var a = Compute(frame, red);
        var b = Compute(frame, blue);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.True(a!.DistanceTo(b!) > 0.7,
            $"distinct colours should be clearly different but distance was {a.DistanceTo(b!)}");
        Assert.Equal(0, a.DistanceTo(a), 9);
    }

    [Fact]
    public void The_3x4_spatial_grid_distinguishes_the_same_colours_in_a_different_layout()
    {
        // Both crops have half red and half blue, but swapped left/right, so a global colour
        // histogram would call them identical while the 3x4 spatial histogram does not.
        var boxA = new PersonBox(100, 100, 160, 200);
        var boxB = new PersonBox(300, 100, 360, 200);
        var frame = new byte[TrackerTestScene.Stride * TrackerTestScene.Height];

        FillTorsoHalf(frame, boxA, leftColour: TrackerTestScene.Red, rightColour: TrackerTestScene.Blue);
        FillTorsoHalf(frame, boxB, leftColour: TrackerTestScene.Blue, rightColour: TrackerTestScene.Red);

        var a = Compute(frame, boxA);
        var b = Compute(frame, boxB);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.True(a!.DistanceTo(b!) > 0.2,
            $"spatial layout should matter but distance was {a.DistanceTo(b!)}");
    }

    [Fact]
    public void A_tiny_torso_crop_produces_no_histogram()
    {
        var frame = TrackerTestScene.Frame();
        var box = new PersonBox(100, 100, 102, 102);

        Assert.Null(Compute(frame, box));
    }

    [Fact]
    public void The_histogram_ignores_the_lower_40_percent_of_the_person_box()
    {
        // Torso is upper 60%: a box from y=100 to y=200 has torso rows 100..159. Changing the
        // trousers below row 160 must not change the appearance.
        var box = new PersonBox(100, 100, 135, 200);
        var frame = new byte[TrackerTestScene.Stride * TrackerTestScene.Height];
        var red = TrackerTestScene.Red;
        for (var y = 100; y < 160; y++)
        for (var x = 100; x < 135; x++)
            Set(frame, x, y, red);

        // Different trousers in the lower part of the box.
        var blue = TrackerTestScene.Blue;
        for (var y = 160; y < 200; y++)
        for (var x = 100; x < 135; x++)
            Set(frame, x, y, blue);

        var changed = (byte[])frame.Clone();
        var green = TrackerTestScene.Green;
        for (var y = 160; y < 200; y++)
        for (var x = 100; x < 135; x++)
            Set(changed, x, y, green);

        var a = Compute(frame, box);
        var b = Compute(changed, box);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Equal(0, a!.DistanceTo(b!), 9);
    }

    private static void FillTorsoHalf(
        byte[] frame,
        PersonBox box,
        (byte B, byte G, byte R) leftColour,
        (byte B, byte G, byte R) rightColour)
    {
        var middle = (int)((box.Left + box.Right) / 2);
        var bottom = (int)(box.Top + 0.6 * box.Height);
        for (var y = (int)box.Top; y < bottom; y++)
        for (var x = (int)box.Left; x < (int)box.Right; x++)
            Set(frame, x, y, x < middle ? leftColour : rightColour);
    }

    private static void Set(byte[] frame, int x, int y, (byte B, byte G, byte R) colour)
    {
        var offset = y * TrackerTestScene.Stride + x * 4;
        frame[offset] = colour.B;
        frame[offset + 1] = colour.G;
        frame[offset + 2] = colour.R;
        frame[offset + 3] = 255;
    }
}
