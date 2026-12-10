namespace ShoresVid.Core.Previews;

/// <summary>Lifecycle of one Camera's Preview receiver.</summary>
public enum PreviewSourceState
{
    /// <summary>Not connected. <see cref="IPreviewSource.Start"/> may be called.</summary>
    Stopped,

    /// <summary>A receiver was created and is waiting for the first frame.</summary>
    Connecting,

    /// <summary>Frames are arriving.</summary>
    Receiving,

    /// <summary>Previews cannot run: no NDI runtime, or no usable source binding.</summary>
    Unavailable,

    /// <summary>The runtime failed while connected. <see cref="IPreviewSource.LastError"/> says why.</summary>
    Faulted,
}

/// <summary>
/// One Camera's Preview. Reads are synchronous and single-consumer: the caller owns each returned
/// <see cref="PreviewFrame"/> and must dispose it so the pooled buffer goes back. Stop and Start may
/// be called between reads; the object is safe to use from one screen thread and a shutdown thread.
/// </summary>
public interface IPreviewSource : IDisposable
{
    string CameraId { get; }

    string NdiName { get; }

    PreviewSourceState State { get; }

    /// <summary>Frames received but discarded because their geometry or pixel format was unusable.</summary>
    long DroppedFrames { get; }

    /// <summary>The last actionable failure or unavailable reason, or null while healthy.</summary>
    string? LastError { get; }

    /// <summary>
    /// Connect to the named source. Returns false and leaves <see cref="State"/> as
    /// <see cref="PreviewSourceState.Unavailable"/> or <see cref="PreviewSourceState.Faulted"/> when
    /// the runtime or binding is not ready; it never throws for those.
    /// </summary>
    bool Start();

    void Stop();

    /// <summary>
    /// Wait up to <paramref name="timeout"/> for one frame. Null means no frame arrived (a normal
    /// timeout, or the source is stopped); check <see cref="State"/> to tell those apart.
    /// </summary>
    PreviewFrame? TryReceive(TimeSpan timeout);
}
