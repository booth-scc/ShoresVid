namespace ShoresVid.Core.Actuation;

/// <summary>
/// Follow steering, raised by the Follow loop. It is exempt from the confirmation (ADR 0004) but
/// still refused unless the Camera is following and is Next or Live. Pan and tilt are signed
/// velocity codes (positive right/up, negative left/down, zero stop); zoom is the absolute lens
/// position the transport sends on the wire. Internal so the app cannot construct a steering
/// command that skips the Follow entry point.
/// </summary>
internal sealed record FollowSteer(int PanVelocity, int TiltVelocity, int ZoomCounts) : CameraCommand;
