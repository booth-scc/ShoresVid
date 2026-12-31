namespace ShoresVid.Core.Perception;

/// <summary>What perception can currently say about one following Camera.</summary>
public enum PerceptionCameraState
{
    /// <summary>No perception worker is running for this Camera.</summary>
    NotFollowing,

    /// <summary>The latest frame produced observations within the staleness window (the list may be empty).</summary>
    Fresh,

    /// <summary>No fresh observation is available: the Picture is missing, stale or slow.</summary>
    Stale,

    /// <summary>Perception failed on a frame; the latest observation is cleared and the reason names the fault.</summary>
    Faulted,
}

/// <summary>
/// Per-Camera perception health for the Follow runtime. The global
/// <see cref="PerceptionAvailability"/> covers startup availability; this covers a running worker.
/// </summary>
public sealed record PerceptionCameraStatus(PerceptionCameraState State, string? Reason = null);
