using ShoresVid.Core.Safety;

namespace ShoresVid.App.Operator;

/// <summary>
/// The safety supervisor's one notification: a stop the supervisor decided on, with its cause and
/// delivery. The screen reports the cause; it never infers one from the last button pressed.
/// </summary>
public interface ISafetyStops
{
    event EventHandler<SafetyStopOutcome>? Stopped;
}
