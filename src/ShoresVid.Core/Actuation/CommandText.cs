using System.Globalization;
using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Actuation;

/// <summary>Volunteer-facing and log-facing names for a command. The two are deliberately different.</summary>
internal static class CommandText
{
    public static string Volunteer(CameraCommand command, string cameraName, ShotConfig? shot) =>
        command switch
        {
            PanTiltNudge nudge => $"nudge {cameraName} ({DescribePanTilt(nudge)})",
            ZoomStep zoom => $"zoom {cameraName} by {Signed(zoom.ZoomCounts)} counts",
            RecallShot recall => $"recall the shot “{shot?.Name ?? recall.ShotId}” on {cameraName}",
            StopCamera => $"stop {cameraName}",
            StartFollowCommand => $"start Follow on {cameraName}",
            FollowSteer steer => $"steer Follow on {cameraName} ({DescribePanTilt(steer.PanVelocity, steer.TiltVelocity)}, zoom {steer.ZoomCounts} counts)",
            _ => $"move {cameraName}",
        };

    public static string Exact(CameraCommand command) =>
        command switch
        {
            PanTiltNudge nudge => $"nudge pan={Signed(nudge.PanCounts)} tilt={Signed(nudge.TiltCounts)} counts",
            ZoomStep zoom => $"zoom={Signed(zoom.ZoomCounts)} counts",
            RecallShot recall => $"recall shot={recall.ShotId}",
            StopCamera => "stop",
            StartFollowCommand => "start-follow",
            FollowSteer steer => $"follow-steer pan={Signed(steer.PanVelocity)} tilt={Signed(steer.TiltVelocity)} velocity, zoom={steer.ZoomCounts} counts",
            _ => command.GetType().Name,
        };

    public static string Effect(CameraCommand command, ShotConfig? shot) =>
        command switch
        {
            PanTiltNudge => "The Live picture will move while you do it.",
            ZoomStep => "The Live picture will change zoom while you do it.",
            RecallShot => $"The Live picture will jump straight to the “{shot?.Name ?? "named"}” shot.",
            StartFollowCommand => "Follow will steer it continuously while it is on Live.",
            StopCamera => "The Live picture will stop moving.",
            _ => "The Live picture will change.",
        };

    private static string DescribePanTilt(PanTiltNudge nudge) =>
        DescribePanTilt(nudge.PanCounts, nudge.TiltCounts);

    private static string DescribePanTilt(int pan, int tilt)
    {
        var parts = new List<string>(2);
        if (pan != 0)
        {
            parts.Add($"pan {Signed(pan)} counts");
        }

        if (tilt != 0)
        {
            parts.Add($"tilt {Signed(tilt)} counts");
        }

        return parts.Count == 0 ? "no movement" : string.Join(", ", parts);
    }

    private static string Signed(int value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return value > 0 ? $"+{text}" : text.Replace("-", "−", StringComparison.Ordinal);
    }
}
