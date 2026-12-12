using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Operator;

/// <summary>
/// Adapts the Core guard to the screen's port. There is no policy here: every call is the
/// guard's, so the screen cannot acquire a path around <see cref="CameraCommandService"/>.
/// </summary>
public sealed class GuardedCameraCommands(CameraCommandService service) : ICameraCommands
{
    private readonly CameraCommandService _service =
        service ?? throw new ArgumentNullException(nameof(service));

    public Task<CommandOutcome> NudgeAsync(string cameraId, int panCounts, int tiltCounts) =>
        _service.NudgeAsync(cameraId, panCounts, tiltCounts);

    public Task<CommandOutcome> ZoomAsync(string cameraId, int zoomCounts) =>
        _service.ZoomAsync(cameraId, zoomCounts);

    public Task<CommandOutcome> RecallAsync(string cameraId, string shotId) =>
        _service.RecallAsync(cameraId, shotId);

    public Task<CommandOutcome> ConfirmAsync(string token, string cameraId, CameraCommand command) =>
        _service.ConfirmAsync(token, cameraId, command);

    public void Cancel(string token) => _service.Cancel(token);

    public CameraStatus Status(string cameraId) => _service.Status(cameraId);

    public void ReloadShots(IReadOnlyList<ShotConfig> shots) => _service.ReloadShots(shots);
}
