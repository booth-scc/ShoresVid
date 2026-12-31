using ShoresVid.Core.Safety;

namespace ShoresVid.App.Operator;

/// <summary>
/// The one wording for a Safety stop cause shared by the notice line and the Follow panel/tile, so
/// the two can never drift. <see cref="SafetyStopCause"/>'s names are for logs; these are the
/// Volunteer-facing sentences.
/// </summary>
internal static class SafetyStopText
{
    public static string Cause(SafetyStopCause? cause) => cause switch
    {
        SafetyStopCause.Quit => "ShoresVid is closing",
        SafetyStopCause.NextChanged => "the switcher moved Next to another camera",
        SafetyStopCause.WentLive => "the camera went Live",
        SafetyStopCause.LeaseLost => "the control stopped renewing",
        SafetyStopCause.Released => "the control was released",
        SafetyStopCause.Offline => "the camera's control link went offline",
        SafetyStopCause.VolunteerStop => "the volunteer stopped Follow",
        SafetyStopCause.LeftNextOrLive => "the camera is no longer on Next or Live",
        SafetyStopCause.SwitcherUnknown => "the switcher state is unknown",
        SafetyStopCause.PerceptionFault => "perception faulted while following",
        _ => "the camera was stopped",
    };
}
