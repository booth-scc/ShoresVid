using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Deterministic 640x360 BGRA Preview fixtures and person observations for the identity tracker
/// tests. No camera, NDI receiver or video file is involved: torsos are solid colours drawn into
/// the upper 60% of each box, which is the crop the spatial HSV histogram reads.
/// </summary>
internal static class TrackerTestScene
{
    public const int Width = 640;
    public const int Height = 360;
    public const int Stride = Width * 4;

    public static readonly FramingPoint DefaultFramingPoint = FramingPoint.FromRule(FramingRule.Default);

    public static readonly (byte B, byte G, byte R) Background = (40, 40, 40);
    public static readonly (byte B, byte G, byte R) Red = (0, 0, 255);
    public static readonly (byte B, byte G, byte R) Blue = (255, 0, 0);
    public static readonly (byte B, byte G, byte R) Green = (0, 255, 0);
    public static readonly (byte B, byte G, byte R) White = (255, 255, 255);

    public static PersonObservation Person(
        double left,
        double top,
        double width = 35,
        double height = 100,
        double confidence = 0.9,
        double? eyeY = null)
    {
        var box = new PersonBox(left, top, left + width, top + height);
        var keypoints = Array.Empty<PoseKeypoint>();
        if (eyeY is { } y)
        {
            var points = new PoseKeypoint[PersonObservation.CocoKeypointCount];
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = new PoseKeypoint(0, 0, 0);
            }

            points[PersonObservation.LeftEye] = new PoseKeypoint(left + width / 2.0, y, 0.9);
            points[PersonObservation.RightEye] = new PoseKeypoint(left + width / 2.0, y, 0.9);
            keypoints = points;
        }

        return new PersonObservation(box, confidence, keypoints);
    }

    public static PersonObservation Centred(
        double centreX,
        double top = 110,
        double width = 35,
        double height = 100,
        double confidence = 0.9,
        double? eyeY = null) =>
        Person(centreX - width / 2.0, top, width, height, confidence, eyeY);

    /// <summary>A fresh 640x360 frame with the background colour and the given torso rectangles.</summary>
    public static byte[] Frame(params (PersonBox Box, (byte B, byte G, byte R) Colour)[] torsos)
    {
        var pixels = new byte[Stride * Height];
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset] = Background.B;
            pixels[offset + 1] = Background.G;
            pixels[offset + 2] = Background.R;
            pixels[offset + 3] = 255;
        }

        foreach (var (box, colour) in torsos)
        {
            var left = Math.Clamp((int)Math.Floor(box.Left), 0, Width);
            var right = Math.Clamp((int)Math.Ceiling(box.Right), 0, Width);
            var top = Math.Clamp((int)Math.Floor(box.Top), 0, Height);
            var bottom = Math.Clamp((int)Math.Ceiling(box.Top + 0.6 * box.Height), 0, Height);

            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    var offset = y * Stride + x * 4;
                    pixels[offset] = colour.B;
                    pixels[offset + 1] = colour.G;
                    pixels[offset + 2] = colour.R;
                    pixels[offset + 3] = 255;
                }
            }
        }

        return pixels;
    }

    public static TrackerUpdate Update(
        PersonTracker tracker,
        IReadOnlyList<PersonObservation> observations,
        double seconds,
        byte[]? frame = null,
        FramingPoint? framingPoint = null)
    {
        if (frame is null)
        {
            return tracker.Update(
                observations,
                framingPoint ?? DefaultFramingPoint,
                TimeSpan.FromSeconds(seconds));
        }

        return tracker.Update(
            observations,
            framingPoint ?? DefaultFramingPoint,
            TimeSpan.FromSeconds(seconds),
            frame,
            Stride,
            Width,
            Height);
    }
}
