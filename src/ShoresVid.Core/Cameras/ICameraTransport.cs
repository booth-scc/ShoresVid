namespace ShoresVid.Core.Cameras;

/// <summary>
/// The only camera control seam above UDP and VISCA. One transport owns one Camera; nothing on the
/// other side of this interface knows a VISCA byte, a sequence number or a socket exists.
///
/// Every method is a state transition, not an exception: a network failure, a silent camera or a
/// camera error reply ends as a <see cref="CameraMoveResult"/> and a log line. Moves are paced and
/// queued by the implementation, and a stop is the one command that bypasses the queue.
/// </summary>
internal interface ICameraTransport : IAsyncDisposable
{
    string CameraId { get; }

    CameraConnectionState State { get; }

    /// <summary>The last position whose pan/tilt and zoom replies both validated, or null.</summary>
    CameraPosition? LastPosition { get; }

    event EventHandler<CameraStateChangedEventArgs>? StateChanged;

    /// <summary>
    /// Offers an absolute pan/tilt move. The returned task ends when the command completes, times
    /// out, is rejected, or is abandoned; callers may fire and forget. Counts are raw wire counts.
    /// </summary>
    Task<CameraMoveResult> MoveToAsync(
        ushort panCounts,
        ushort tiltCounts,
        byte panSpeed = 10,
        byte tiltSpeed = 10,
        CancellationToken cancellationToken = default);

    /// <summary>Offers an absolute zoom move. Counts are raw wire counts.</summary>
    Task<CameraMoveResult> ZoomToAsync(ushort zoomCounts, CancellationToken cancellationToken = default);

    /// <summary>
    /// Offers a Follow steering tick: pan/tilt velocity and an absolute zoom position. A newer tick
    /// supersedes an older pending tick instead of queueing behind it. Reachable only through the
    /// Actuation guard's Follow-steering entry point.
    /// </summary>
    Task<CameraMoveResult> FollowSteerAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        SteerFollowAsync(panVelocity, tiltVelocity, zoomCounts, cancellationToken);

    /// <summary>Alias for <see cref="FollowSteerAsync"/>; one of the two must be implemented.</summary>
    Task<CameraMoveResult> SteerFollowAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        FollowSteerAsync(panVelocity, tiltVelocity, zoomCounts, cancellationToken);

    /// <summary>
    /// Sends the explicit stop now, drops every queued move, and abandons the move in flight.
    /// Repeated calls are safe; each one still sends the stop. The result says whether the camera
    /// acknowledged it, so a safety stop that could not be delivered can be reported rather than
    /// assumed.
    /// </summary>
    Task<CameraMoveResult> StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls pan/tilt and zoom, at most once per configured poll interval across all callers.
    /// Returns null when the camera did not answer both inquiries with valid replies.
    /// </summary>
    Task<CameraPosition?> PollPositionAsync(CancellationToken cancellationToken = default);
}
