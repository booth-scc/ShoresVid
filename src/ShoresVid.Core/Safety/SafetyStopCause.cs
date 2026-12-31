namespace ShoresVid.Core.Safety;

/// <summary>
/// Why the safety supervisor stopped a Camera. The screen reports this cause rather than guessing
/// from the last command, and the log records it once per stop.
/// </summary>
public enum SafetyStopCause
{
    /// <summary>The app is closing; every Camera gets one best-effort stop inside the shutdown budget.</summary>
    Quit,

    /// <summary>The switcher's Next moved away from the Camera whose manual move was in flight.</summary>
    NextChanged,

    /// <summary>The Camera whose manual move was in flight became Live.</summary>
    WentLive,

    /// <summary>A held move stopped renewing its lease; the volunteer's hand left the control.</summary>
    LeaseLost,

    /// <summary>The caller released the control deliberately.</summary>
    Released,

    /// <summary>The Camera's control link went offline and queued motion will not resume.</summary>
    Offline,

    /// <summary>The volunteer stopped Follow, or ended it with a manual pan/tilt move or Shot recall.</summary>
    VolunteerStop,

    /// <summary>The Camera left Next and Live after a Cut or a staging change.</summary>
    LeftNextOrLive,

    /// <summary>The switcher state is unknown or disconnected, so Follow fails closed.</summary>
    SwitcherUnknown,

    /// <summary>Perception failed while following; Follow ended and the Camera was stopped.</summary>
    PerceptionFault,
}
