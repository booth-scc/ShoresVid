namespace ShoresVid.FramingController.Overlay.Picture;

/// <summary>A point in the room, in degrees relative to the camera's zero: pan right/left, tilt up/down.</summary>
public readonly record struct WorldPoint(double PanDegrees, double ElevationDegrees);

public sealed record SpeakerState(
    double AzimuthDegrees,
    double SpeedDegreesPerSecond,
    string Phase);

/// <summary>
/// A scripted service-like walk, so the controller can be judged without a rehearsal.
/// The speaker stands, walks right, stands, walks left across the camera, stands, and
/// walks back to centre, in a 20 s loop. The standing phases carry a slow +/-0.12 deg
/// sway — inside any sane dead zone — so "does a standing speaker move the shot?" is
/// something you can watch rather than assume.
/// </summary>
public static class SpeakerScenario
{
    public const double BodyHeightDegrees = 9.4;   // ~1.6 m at 10 m
    public const double BodyWidthDegrees = 3.2;
    public const double EyeElevationDegrees = -1.2; // camera above eye level
    public const double LoopSeconds = 20.0;

    private static readonly Segment[] Segments =
    [
        new(Start: 0,  End: 2,  From: 0,   To: 0,   Phase: "standing, centre"),
        new(Start: 2,  End: 6,  From: 0,   To: 14,  Phase: "walking right"),
        new(Start: 6,  End: 9,  From: 14,  To: 14,  Phase: "standing, right"),
        new(Start: 9,  End: 13, From: 14,  To: -14, Phase: "walking left"),
        new(Start: 13, End: 16, From: -14, To: -14, Phase: "standing, left"),
        new(Start: 16, End: 20, From: -14, To: 0,   Phase: "walking right, back to centre"),
    ];

    public static SpeakerState Sample(double seconds)
    {
        var t = seconds % LoopSeconds;
        if (t < 0) t += LoopSeconds;

        foreach (var segment in Segments)
        {
            if (t < segment.Start || t > segment.End) continue;

            var span = segment.End - segment.Start;
            var u = span <= 0 ? 0 : Math.Clamp((t - segment.Start) / span, 0, 1);
            var position = segment.From + (segment.To - segment.From) * u;
            var speed = span <= 0 ? 0 : (segment.To - segment.From) / span;

            // Slow sway while standing; it is deliberately below the lead-room speed gate.
            var sway = 0.12 * Math.Sin(2 * Math.PI * t / 2.5);
            var swaySpeed = 0.12 * 2 * Math.PI / 2.5 * Math.Cos(2 * Math.PI * t / 2.5);

            return new SpeakerState(position + sway, speed + swaySpeed, segment.Phase);
        }

        return new SpeakerState(0, 0, "standing, centre");
    }

    private sealed record Segment(double Start, double End, double From, double To, string Phase);
}
