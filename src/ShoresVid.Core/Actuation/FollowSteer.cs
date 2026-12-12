namespace ShoresVid.Core.Actuation;

/// <summary>
/// Follow steering, raised by the Follow loop. It is exempt from the confirmation (ADR 0004) but
/// still refused unless the Camera is Next or Live. Internal so the app cannot construct a
/// steering command that skips the Follow entry point.
/// </summary>
internal sealed record FollowSteer(int PanCounts, int TiltCounts) : CameraCommand;
