using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;

namespace ShoresVid.Core.Follow;

/// <summary>The Follow state of one Camera as the screen and logs may see it.</summary>
public enum FollowState
{
    /// <summary>No Follow session is running for this Camera.</summary>
    Off,

    /// <summary>Follow is running and steering on the bound person.</summary>
    Following,

    /// <summary>Follow is holding the pose and zoom with an explicit stop until the bound person returns.</summary>
    Lost,

    /// <summary>Follow ended with a named cause and the Camera was stopped.</summary>
    Stopped,

    /// <summary>Follow could not start; <see cref="FollowCameraState.Reason"/> says why.</summary>
    Unavailable,
}

/// <summary>
/// One Camera's Follow snapshot for the operator screen. It carries the state, the effective Shot
/// size, whether the geometry in use is estimated and its fields/sources, the unavailable or Lost
/// reason, the stop cause, the current pose, the prediction horizon and its basis, and the framing
/// rule in use.
/// </summary>
public sealed record FollowCameraState(
    string CameraId,
    FollowState State,
    ShotSize? ShotSize,
    bool Estimated,
    IReadOnlyList<EstimatedGeometryField> EstimatedFields,
    string? Reason,
    SafetyStopCause? StopCause,
    CameraPose? Pose,
    TimeSpan? PredictionHorizon,
    string? HorizonBasis,
    FramingRule? Rule,
    string? RuleSource)
{
    public bool IsFollowing => State is FollowState.Following or FollowState.Lost;

    public static FollowCameraState Off(string cameraId) =>
        new(cameraId, FollowState.Off, null, false, [], null, null, null, null, null, null, null);
}

/// <summary>
/// The app's seam to Follow. It owns one session per following Camera (at most two), exposes the
/// per-Camera state snapshot and the list of following Cameras, and drives Start, the guard's Live
/// confirmation, Cancel and Stop. It owns no transport and no NDI handle: steering goes through
/// <see cref="CameraCommandService"/> and frames through the Camera's single Preview tap.
/// </summary>
public interface IFollowRuntime : IAsyncDisposable
{
    FollowCameraState Snapshot(string cameraId);

    IReadOnlyList<FollowCameraState> Snapshots { get; }

    IReadOnlyList<string> FollowingCameras { get; }

    Task<CommandOutcome> StartAsync(string cameraId, CancellationToken cancellationToken = default);

    Task<CommandOutcome> ConfirmStartAsync(
        string token,
        string cameraId,
        CameraCommand command,
        CancellationToken cancellationToken = default);

    void CancelStart(string token);

    Task<CommandOutcome> StopAsync(string cameraId, CancellationToken cancellationToken = default);
}
