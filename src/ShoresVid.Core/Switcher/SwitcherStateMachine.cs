namespace ShoresVid.Core.Switcher;

/// <summary>
/// The switcher truth state machine: handshake, program/preview inputs, transition position,
/// silence and disconnection. It knows nothing about sockets or packet bytes, so every rule in
/// the ticket can be tested with a controlled clock.
/// </summary>
public sealed class SwitcherStateMachine
{
    private readonly Lock _gate = new();
    private readonly TimeSpan _silenceTimeout;
    private readonly TimeProvider _timeProvider;

    private SwitcherConnection _connection = SwitcherConnection.Disconnected;
    private int? _program;
    private int? _preview;
    private bool _inTransition;
    private bool _awaitingProgramAfterTransition;
    private bool _awaitingPreviewAfterTransition;
    private SwitcherLastKnown? _lastKnown;
    private DateTimeOffset? _lastContact;
    private DateTimeOffset? _updatedAt;

    public SwitcherStateMachine(TimeSpan silenceTimeout, TimeProvider? timeProvider = null)
    {
        if (silenceTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(silenceTimeout),
                "Silence must be longer than zero.");
        }

        _silenceTimeout = silenceTimeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>A socket is being opened and the handshake sent; no cached values survive.</summary>
    public void BeginConnection()
    {
        lock (_gate)
        {
            _connection = SwitcherConnection.Connecting;
            _program = null;
            _preview = null;
            _inTransition = false;
            _awaitingProgramAfterTransition = false;
            _awaitingPreviewAfterTransition = false;
            _lastKnown = null;
            _lastContact = null;
            _updatedAt = null;
        }
    }

    /// <summary>The switcher accepted the session. Inputs are still unknown until they arrive.</summary>
    public void HandshakeAccepted()
    {
        lock (_gate)
        {
            _connection = SwitcherConnection.Connected;
            _lastContact = _timeProvider.GetUtcNow();
        }
    }

    /// <summary>Any valid packet proves the session is alive without moving the switcher state.</summary>
    public void ObservePacket()
    {
        lock (_gate)
        {
            if (_connection == SwitcherConnection.Connected)
            {
                _lastContact = _timeProvider.GetUtcNow();
            }
        }
    }

    public void ProgramInput(int source)
    {
        lock (_gate)
        {
            if (_connection != SwitcherConnection.Connected)
            {
                return;
            }

            _program = source;
            _awaitingProgramAfterTransition = false;
            MarkUpdate();
        }
    }

    public void PreviewInput(int source)
    {
        lock (_gate)
        {
            if (_connection != SwitcherConnection.Connected)
            {
                return;
            }

            _preview = source;
            _awaitingPreviewAfterTransition = false;
            MarkUpdate();
        }
    }

    /// <summary>
    /// The M/E's in-transition flag. The public description does not fix the order in which the
    /// switcher reports the end of a transition and the swapped program/preview inputs, so the
    /// state stays <see cref="SwitcherPhase.InTransition"/> until both inputs have been seen
    /// again after the transition ends. That keeps both inputs on air for the guard rather than
    /// briefly reporting a program input that may already be off air.
    /// </summary>
    public void TransitionPosition(bool inTransition)    {
        lock (_gate)
        {
            if (_connection != SwitcherConnection.Connected)
            {
                return;
            }

            if (inTransition)
            {
                _inTransition = true;
                _awaitingProgramAfterTransition = false;
                _awaitingPreviewAfterTransition = false;
            }
            else if (_inTransition)
            {
                _inTransition = false;
                _awaitingProgramAfterTransition = true;
                _awaitingPreviewAfterTransition = true;
            }

            MarkUpdate();
        }
    }

    /// <summary>The session ended: a socket error, a failed handshake or an explicit stop.</summary>
    public void Disconnected()
    {
        lock (_gate)
        {
            RetainLastKnown();
            _connection = SwitcherConnection.Disconnected;
            _program = null;
            _preview = null;
            _inTransition = false;
            _awaitingProgramAfterTransition = false;
            _awaitingPreviewAfterTransition = false;
            _lastContact = null;
        }
    }

    /// <summary>
    /// The current honest snapshot. Silence past the timeout is applied here before the
    /// snapshot is built, so a reader can never get a stale value presented as current; the
    /// client's session loop polls this and reconnects when it no longer says Connected.
    /// </summary>
    public SwitcherSnapshot Snapshot()
    {
        lock (_gate)
        {
            if (SilenceExceededLocked())
            {
                RetainLastKnown();
                _connection = SwitcherConnection.Disconnected;
                _program = null;
                _preview = null;
                _inTransition = false;
                _awaitingProgramAfterTransition = false;
                _awaitingPreviewAfterTransition = false;
                _lastContact = null;
            }

            var now = _timeProvider.GetUtcNow();
            var phase = PhaseLocked();
            var live = phase == SwitcherPhase.Unknown ? null : _program;
            var next = phase == SwitcherPhase.Unknown ? null : _preview;

            return new SwitcherSnapshot(
                _connection,
                phase,
                live,
                next,
                OnAirLocked(phase, live, next),
                _lastKnown,
                _updatedAt,
                _updatedAt is { } updated ? now - updated : null);
        }
    }

    private bool SilenceExceededLocked() =>
        _connection == SwitcherConnection.Connected &&
        _lastContact is { } lastContact &&
        _timeProvider.GetUtcNow() - lastContact > _silenceTimeout;

    private SwitcherPhase PhaseLocked()
    {
        if (_connection != SwitcherConnection.Connected || _program is null || _preview is null)
        {
            return SwitcherPhase.Unknown;
        }

        return _inTransition || _awaitingProgramAfterTransition || _awaitingPreviewAfterTransition
            ? SwitcherPhase.InTransition
            : SwitcherPhase.Stable;
    }

    private static IReadOnlyList<int> OnAirLocked(
        SwitcherPhase phase,
        int? live,
        int? next) =>
        phase switch
        {
            SwitcherPhase.Stable when live is { } only => [only],
            SwitcherPhase.InTransition when live is { } from && next is { } to =>
                from == to ? [from] : [from, to],
            _ => [],
        };

    private void MarkUpdate()
    {
        var now = _timeProvider.GetUtcNow();
        _lastContact = now;
        _updatedAt = now;
    }

    private void RetainLastKnown()
    {
        if (_program is { } program && _preview is { } preview)
        {
            _lastKnown = new SwitcherLastKnown(program, preview, _updatedAt ?? _timeProvider.GetUtcNow());
        }
    }
}
