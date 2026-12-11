using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Operator;

/// <summary>
/// The App layer's whole camera surface: the guard's commands plus a read-only link status. The
/// view model never sees a transport, and the production implementation is
/// <see cref="GuardedCameraCommands"/>, a one-line adapter over
/// <see cref="CameraCommandService"/>.
/// </summary>
public interface ICameraCommands
{
    Task<CommandOutcome> NudgeAsync(string cameraId, int panCounts, int tiltCounts);

    Task<CommandOutcome> ZoomAsync(string cameraId, int zoomCounts);

    Task<CommandOutcome> RecallAsync(string cameraId, string shotId);

    Task<CommandOutcome> ConfirmAsync(string token, string cameraId, CameraCommand command);

    void Cancel(string token);

    CameraStatus Status(string cameraId);

    /// <summary>A saved Shot becomes recallable without a restart; it moves nothing by itself.</summary>
    void ReloadShots(IReadOnlyList<ShotConfig> shots);
}
