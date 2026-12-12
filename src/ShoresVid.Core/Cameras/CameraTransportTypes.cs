namespace ShoresVid.Core.Cameras;

/// <summary>
/// What the app can know about a Camera's control link. VISCA-over-IP is UDP and connectionless:
/// <see cref="Online"/> means the camera answered recently, not that a socket is connected.
/// </summary>
public enum CameraConnectionState
{
    /// <summary>Opening the socket or waiting for the first answer.</summary>
    Connecting,

    /// <summary>The camera answered a command or inquiry recently.</summary>
    Online,

    /// <summary>Repeated conversations went unanswered; queued work has been abandoned.</summary>
    Offline,
}

/// <summary>
/// One raw position read from a Camera. The counts are the wire values, not degrees: whether the
/// position space is signed or where its zero sits is unverified (research §1.2, §10.4), so the
/// calibration layer owns the interpretation. Axis meaning is likewise unconfirmed for zoom.
/// </summary>
public readonly record struct CameraPosition(ushort PanCounts, ushort TiltCounts, ushort ZoomCounts);

/// <summary>The terminal result of a move that was offered to a transport.</summary>
public enum CameraMoveOutcome
{
    /// <summary>The camera acknowledged and completed the command.</summary>
    Completed,

    /// <summary>The transport already holds its maximum outstanding moves; nothing was sent.</summary>
    QueueFull,

    /// <summary>A stop (or transport shutdown) abandoned the move before it was confirmed.</summary>
    Preempted,

    /// <summary>The camera is not answering, so the move was never sent.</summary>
    Offline,

    /// <summary>The camera never replied in time, including the one idempotent retry.</summary>
    TimedOut,

    /// <summary>The camera answered with a non-protocol error, e.g. syntax error or not executable.</summary>
    Rejected,

    /// <summary>The camera answered buffer full (0x03): both of its command sockets are busy.</summary>
    BufferFull,

    /// <summary>The caller cancelled the move while it was still queued.</summary>
    Cancelled,

    /// <summary>The transport was disposed before the move finished.</summary>
    Shutdown,

    /// <summary>The send failed or the reply was unintelligible; the detail says which.</summary>
    Failed,
}

/// <summary>Why a move ended as it did, in words an operator log can carry.</summary>
public readonly record struct CameraMoveResult(CameraMoveOutcome Outcome, string Detail)
{
    public bool Succeeded => Outcome == CameraMoveOutcome.Completed;

    public override string ToString() => $"{Outcome}: {Detail}";
}

public sealed class CameraStateChangedEventArgs(CameraConnectionState previous, CameraConnectionState current)
    : EventArgs
{
    public CameraConnectionState Previous { get; } = previous;

    public CameraConnectionState Current { get; } = current;
}
