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
}
