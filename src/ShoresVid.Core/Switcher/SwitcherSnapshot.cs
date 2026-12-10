namespace ShoresVid.Core.Switcher;

/// <summary>How the controller's session with the switcher stands, not what the switcher is showing.</summary>
public enum SwitcherConnection
{
    Disconnected,
    Connecting,
    Connected,
}

/// <summary>What can honestly be said about Live and Next.</summary>
public enum SwitcherPhase
{
    /// <summary>No complete, current truth: the guard must fail closed.</summary>
    Unknown,

    /// <summary>Program and preview are known and no transition is in progress.</summary>
    Stable,

    /// <summary>A transition is in progress; the outgoing and incoming inputs are both on air.</summary>
    InTransition,
}

/// <summary>
/// The last values that were confirmed before the connection was lost. They are stale by
/// definition and are never reported as <see cref="SwitcherSnapshot.Live"/> or
/// <see cref="SwitcherSnapshot.Next"/>.
/// </summary>
public sealed record SwitcherLastKnown(int Live, int Next, DateTimeOffset At);

/// <summary>
/// One immutable answer to "what is on Live and Next right now".
/// <see cref="Live"/> and <see cref="Next"/> are null whenever the state is unknown.
/// </summary>
public sealed record SwitcherSnapshot(
    SwitcherConnection Connection,
    SwitcherPhase Phase,
    int? Live,
    int? Next,
    IReadOnlyList<int> OnAirInputs,
    SwitcherLastKnown? LastKnown,
    DateTimeOffset? UpdatedAt,
    TimeSpan? Age)
{
    /// <summary>True only when the guard may use <see cref="Live"/> and <see cref="Next"/> as current truth.</summary>
    public bool IsUsable => Phase != SwitcherPhase.Unknown && Connection == SwitcherConnection.Connected;
}

/// <summary>The port the rest of the app depends on for switcher truth.</summary>
public interface ISwitcherState
{
    SwitcherSnapshot Current { get; }

    /// <summary>
    /// Raised after a valid packet, a session change or a transition may have moved Live, Next or
    /// the phase. The snapshot is the same one <see cref="Current"/> would return. This is a
    /// notification seam for observers such as the safety supervisor; it carries no policy.
    /// </summary>
    event EventHandler<SwitcherSnapshot>? Changed;
}
