namespace ShoresVid.Core.Actuation;

/// <summary>
/// One operator command that would move a Camera. The guard names the exact command it is
/// evaluating, binding a confirmation to these values and to no others.
/// </summary>
public abstract record CameraCommand
{
    /// <summary>Internal so no assembly outside the guard module can invent a command that skips the policy.</summary>
    internal CameraCommand()
    {
    }

    public static CameraCommand Nudge(int panCounts, int tiltCounts) =>
        new PanTiltNudge(panCounts, tiltCounts);

    public static CameraCommand Zoom(int zoomCounts) => new ZoomStep(zoomCounts);

    public static CameraCommand Recall(string shotId) => new RecallShot(shotId);

    public static CameraCommand Stop() => new StopCamera();

    public static CameraCommand StartFollow() => new StartFollowCommand();
}

/// <summary>A pan/tilt nudge in the transport's raw counts, applied relative to the reported position.</summary>
public sealed record PanTiltNudge(int PanCounts, int TiltCounts) : CameraCommand;

/// <summary>A zoom step in the transport's raw counts. The wire direction is unverified, so the guard never calls it in or out.</summary>
public sealed record ZoomStep(int ZoomCounts) : CameraCommand;

/// <summary>A saved Shot recall. Guarded exactly like a move.</summary>
public sealed record RecallShot(string ShotId) : CameraCommand;

/// <summary>An explicit stop. Always permitted by the policy; the transport reports its own outcome.</summary>
public sealed record StopCamera : CameraCommand;

/// <summary>Binds Follow to a Camera. Follow steering itself has a separate, confirmation-exempt entry point.</summary>
public sealed record StartFollowCommand : CameraCommand;
