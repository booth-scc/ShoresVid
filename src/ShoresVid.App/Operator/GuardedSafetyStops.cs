using ShoresVid.Core.Safety;

namespace ShoresVid.App.Operator;

/// <summary>Adapts <see cref="CameraSafetySupervisor"/> to the screen's read-only notification port.</summary>
public sealed class GuardedSafetyStops(CameraSafetySupervisor supervisor) : ISafetyStops
{
    private readonly CameraSafetySupervisor _supervisor =
        supervisor ?? throw new ArgumentNullException(nameof(supervisor));

    public event EventHandler<SafetyStopOutcome>? Stopped
    {
        add => _supervisor.Stopped += value;
        remove => _supervisor.Stopped -= value;
    }

    public void BeginHold(string cameraId) => _supervisor.BeginHold(cameraId);

    public bool Renew(string cameraId) => _supervisor.Renew(cameraId);

    public void AbandonHold(string cameraId) => _supervisor.AbandonHold(cameraId);

    public Task<SafetyStopOutcome> ReleaseAsync(
        string cameraId,
        CancellationToken cancellationToken = default) =>
        _supervisor.ReleaseAsync(cameraId, cancellationToken);
}
