using ShoresVid.Core.Safety;

namespace ShoresVid.App.Operator;

/// <summary>
/// The safety supervisor's held-move lease and its one notification: a stop the supervisor decided
/// on, with its cause and delivery. The screen reports the cause; it never infers one from the last
/// button pressed.
/// </summary>
public interface ISafetyStops
{
    event EventHandler<SafetyStopOutcome>? Stopped;

    void BeginHold(string cameraId);

    bool Renew(string cameraId);

    void AbandonHold(string cameraId);

    Task<SafetyStopOutcome> ReleaseAsync(
        string cameraId,
        CancellationToken cancellationToken = default);
}
