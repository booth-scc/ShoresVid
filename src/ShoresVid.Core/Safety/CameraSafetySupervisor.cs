using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Safety;

/// <summary>
/// The one owner of "why did that Camera stop". It watches the switcher, the transports and the
/// caller's held-move leases, and turns each into a stop with a named cause. A stop is reported
/// whether or not the transport could deliver it; it is never retried blindly.
/// </summary>
public sealed class CameraSafetySupervisor : IAsyncDisposable
{
    private readonly CameraCommandService _commands;
    private readonly ISwitcherState _switcher;
    private readonly IAppLog _log;
    private readonly TimeProvider _time;
    private readonly SafetyOptions _options;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HoldState> _holds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _switcherInputs = new(StringComparer.Ordinal);
    private SwitcherSnapshot _lastSwitcher;
    private int _disposed;

    public CameraSafetySupervisor(
        CameraCommandService commands,
        ISwitcherState switcher,
        IAppLog log,
        TimeProvider? timeProvider = null,
        SafetyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(switcher);
        ArgumentNullException.ThrowIfNull(log);

        _commands = commands;
        _switcher = switcher;
        _log = log;
        _time = timeProvider ?? TimeProvider.System;
        _options = options ?? new SafetyOptions();
        _options.Validate();
        _lastSwitcher = switcher.Current;

        foreach (var (cameraId, transport) in commands.Transports)
        {
            _switcherInputs[cameraId] = commands.Camera(cameraId).SwitcherInput;
            transport.StateChanged += OnCameraStateChanged;
        }

        _switcher.Changed += OnSwitcherChanged;
        _commands.SetStopWithCauseHandler(
            (cameraId, cause, cancellationToken) => StopFollowEndAsync(cameraId, cause, cancellationToken));
    }

    /// <summary>Raised once for every stop the supervisor actually decided to send, whatever its delivery.</summary>
    public event EventHandler<SafetyStopOutcome>? Stopped;

    /// <summary>Marks the start of a manual move the caller will renew while the control is held.</summary>
    public void BeginHold(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _ = KnownCamera(cameraId);

        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold))
            {
                hold = new HoldState();
                _holds[cameraId] = hold;
            }

            if (!hold.Active)
            {
                hold.Generation++;
                hold.LastCause = null;
            }

            hold.Active = true;
            hold.Deadline = _time.GetUtcNow() + _options.LeaseLifetime;
            hold.Timer ??= _time.CreateTimer(
                OnLeaseExpired,
                cameraId,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);
            hold.Timer.Change(_options.LeaseLifetime, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Refreshes a held move's lease. A renewal after the move was stopped does not resurrect it.</summary>
    public bool Renew(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold) || !hold.Active)
            {
                return false;
            }

            hold.Deadline = _time.GetUtcNow() + _options.LeaseLifetime;
            hold.Timer?.Change(_options.LeaseLifetime, Timeout.InfiniteTimeSpan);
            return true;
        }
    }

    /// <summary>
    /// Ends a hold before any move was sent, without asking the camera to stop. Used when the guard
    /// refuses or asks for confirmation on the press: nothing moved, so there is nothing to stop,
    /// and no lease should be left to lapse later.
    /// </summary>
    public void AbandonHold(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold) || !hold.Active)
            {
                return;
            }

            hold.Active = false;
            hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Stops a held move now. Releasing a move that is already stopped sends nothing.</summary>
    public async Task<SafetyStopOutcome> ReleaseAsync(
        string cameraId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        KnownCamera(cameraId);

        if (!RentStop(cameraId, SafetyStopCause.Released, requireHeld: true))
        {
            return Skipped(cameraId, SafetyStopCause.Released, "no manual move was in flight");
        }

        var (delivery, detail) = await AskCameraToStopAsync(cameraId, cancellationToken)
            .ConfigureAwait(false);
        return Report(cameraId, SafetyStopCause.Released, delivery, detail);
    }

    /// <summary>Stops one Camera with an explicit cause and reports the delivery outcome.</summary>
    public async Task<SafetyStopOutcome> StopAsync(
        string cameraId,
        SafetyStopCause cause,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        KnownCamera(cameraId);

        if (Volatile.Read(ref _disposed) != 0 && cause != SafetyStopCause.Quit)
        {
            return Skipped(cameraId, cause, "the supervisor is disposed");
        }

        if (!RentStop(cameraId, cause, requireHeld: false))
        {
            return Skipped(cameraId, cause, "this cause already stopped the current motion");
        }

        var (delivery, detail) = await AskCameraToStopAsync(cameraId, cancellationToken)
            .ConfigureAwait(false);
        return Report(cameraId, cause, delivery, detail);
    }

    /// <summary>
    /// A Follow ending is its own motion even when the same cause ended an earlier Follow on that
    /// Camera, so it opens a new stop generation instead of being deduplicated as the same lease.
    /// </summary>
    private Task<SafetyStopOutcome> StopFollowEndAsync(
        string cameraId,
        SafetyStopCause cause,
        CancellationToken cancellationToken)
    {
        KnownCamera(cameraId);
        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold))
            {
                hold = new HoldState();
                _holds[cameraId] = hold;
            }

            hold.Active = false;
            hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            hold.Generation++;
            hold.LastCause = null;
        }

        return StopAsync(cameraId, cause, cancellationToken);
    }

    private async Task<(SafetyStopDelivery Delivery, string Detail)> AskCameraToStopAsync(
        string cameraId,
        CancellationToken cancellationToken)
    {
        CommandOutcome outcome;
        try
        {
            outcome = await _commands.StopAsync(cameraId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (SafetyStopDelivery.Undelivered, "the stop was cancelled before it was sent");
        }
        catch (Exception exception)
        {
            return (SafetyStopDelivery.Undelivered, $"the stop threw: {exception.Message}");
        }

        return outcome switch
        {
            CommandOutcome.Applied applied when applied.TransportResults.All(result => result.Succeeded) =>
                (SafetyStopDelivery.Delivered, "the camera acknowledged the stop"),
            CommandOutcome.Applied applied =>
                (SafetyStopDelivery.Undelivered,
                    applied.TransportResults.FirstOrDefault(result => !result.Succeeded) is { } failed
                        ? $"the camera did not confirm the stop: {failed.Outcome} — {failed.Detail}"
                        : "the camera did not confirm the stop"),
            CommandOutcome.Refused refused =>
                (SafetyStopDelivery.Undelivered, refused.Reason),
            _ =>
                (SafetyStopDelivery.Undelivered, "the stop was not sent"),
        };
    }

    /// <summary>
    /// Stops every Camera once with one cause, inside a single budget for the whole pass. A stop
    /// that ignores cancellation still cannot hold shutdown past the budget.
    /// </summary>
    public async Task<IReadOnlyList<SafetyStopOutcome>> StopAllAsync(
        SafetyStopCause cause,
        CancellationToken cancellationToken = default)
    {
        var cameraIds = _commands.Transports.Keys.ToArray();
        using var budget = new CancellationTokenSource(_options.ShutdownBudget, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);

        var stops = cameraIds
            .Select(cameraId => StopWithinAsync(cameraId, cause, linked.Token, budget.Token))
            .ToArray();

        return await Task.WhenAll(stops).ConfigureAwait(false);
    }

    private async Task<SafetyStopOutcome> StopWithinAsync(
        string cameraId,
        SafetyStopCause cause,
        CancellationToken stopToken,
        CancellationToken budgetToken)
    {
        if (!RentStop(cameraId, cause, requireHeld: false))
        {
            return Skipped(cameraId, cause, "this cause already stopped the current motion");
        }

        SafetyStopDelivery delivery;
        string detail;

        try
        {
            (delivery, detail) = await AskCameraToStopAsync(cameraId, stopToken)
                .WaitAsync(budgetToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            delivery = SafetyStopDelivery.Undelivered;
            detail =
                $"the stop was not confirmed within the {_options.ShutdownBudget.TotalMilliseconds:0} ms safety budget";
        }

        return Report(cameraId, cause, delivery, detail);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _switcher.Changed -= OnSwitcherChanged;
        _commands.SetStopWithCauseHandler(null);

        foreach (var transport in _commands.Transports.Values)
        {
            transport.StateChanged -= OnCameraStateChanged;
        }

        lock (_gate)
        {
            foreach (var hold in _holds.Values)
            {
                hold.Active = false;
                hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                hold.Timer?.Dispose();
                hold.Timer = null;
            }
        }

        _commands.EndAllFollows(SafetyStopCause.Quit, "ShoresVid is closing");
        await StopAllAsync(SafetyStopCause.Quit).ConfigureAwait(false);
    }

    private void OnSwitcherChanged(object? sender, SwitcherSnapshot snapshot)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        SwitcherSnapshot previous;
        List<string> held;

        lock (_gate)
        {
            previous = _lastSwitcher;
            _lastSwitcher = snapshot;
            held = [.. _holds.Where(pair => pair.Value.Active).Select(pair => pair.Key)];
        }

        if (!snapshot.IsUsable || !previous.IsUsable)
        {
            return;
        }

        foreach (var cameraId in held)
        {
            if (!_switcherInputs.TryGetValue(cameraId, out var input))
            {
                continue;
            }

            var wasLive = previous.Live == input || previous.LiveInputs.Contains(input);
            var isLive = snapshot.Live == input || snapshot.LiveInputs.Contains(input);

            // ADR 0004: a Follow that was started deliberately carries on when its Camera goes
            // Live. It is the operator's manual move that must stop, not the Follow's steering.
            if (!wasLive && isLive && !_commands.IsFollowing(cameraId))
            {
                StopHeldInBackground(cameraId, SafetyStopCause.WentLive);
            }
            else if (previous.Next == input && snapshot.Next != input)
            {
                StopHeldInBackground(cameraId, SafetyStopCause.NextChanged);
            }
        }
    }

    private void OnCameraStateChanged(object? sender, CameraStateChangedEventArgs change)
    {
        if (Volatile.Read(ref _disposed) != 0 || sender is not ICameraTransport transport)
        {
            return;
        }

        var cameraId = transport.CameraId;
        var name = _commands.Camera(cameraId).Name;

        if (change.Current == CameraConnectionState.Offline)
        {
            _log.Warning(
                "safety.offline",
                $"{name} went offline. Its queued motion was dropped and will not resume on reconnect.",
                ("camera", cameraId),
                ("previous", change.Previous.ToString()),
                ("current", change.Current.ToString()),
                ("outcome", "Reported"));
        }
        else if (change.Previous == CameraConnectionState.Offline)
        {
            _log.Information(
                "safety.online",
                $"{name} is online again. No queued motion resumes.",
                ("camera", cameraId),
                ("previous", change.Previous.ToString()),
                ("current", change.Current.ToString()),
                ("outcome", "Reported"));
        }

        if (change.Current != CameraConnectionState.Offline)
        {
            return;
        }

        _commands.EndFollow(cameraId, SafetyStopCause.Offline, "the camera went offline", queueStop: false);
        if (RentStop(cameraId, SafetyStopCause.Offline, requireHeld: false))
        {
            _ = StopInBackgroundAsync(cameraId, SafetyStopCause.Offline);
        }
    }

    private void StopHeldInBackground(string cameraId, SafetyStopCause cause)
    {
        if (RentStop(cameraId, cause, requireHeld: true))
        {
            _ = StopInBackgroundAsync(cameraId, cause);
        }
    }

    private void OnLeaseExpired(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var cameraId = (string)state!;
        bool expired;

        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold) || !hold.Active)
            {
                return;
            }

            expired = _time.GetUtcNow() >= hold.Deadline;
        }

        if (expired)
        {
            StopHeldInBackground(cameraId, SafetyStopCause.LeaseLost);
        }
    }

    private async Task StopInBackgroundAsync(string cameraId, SafetyStopCause cause)
    {
        try
        {
            var (delivery, detail) = await AskCameraToStopAsync(cameraId, CancellationToken.None)
                .ConfigureAwait(false);
            Report(cameraId, cause, delivery, detail);
        }
        catch (Exception exception)
        {
            _log.Error(
                "safety.stop.failed",
                $"{cameraId} stop ({cause}) threw instead of reporting: {exception.Message}",
                ("camera", cameraId),
                ("cause", cause.ToString()),
                ("outcome", "Undelivered"),
                ("detail", exception.Message));
        }
    }

    private bool RentStop(string cameraId, SafetyStopCause cause, bool requireHeld)
    {
        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold))
            {
                hold = new HoldState();
                _holds[cameraId] = hold;
            }

            if (requireHeld && !hold.Active)
            {
                return false;
            }

            if (hold.LastCause == cause && hold.LastStoppedGeneration == hold.Generation)
            {
                return false;
            }

            hold.Active = false;
            hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            hold.LastCause = cause;
            hold.LastStoppedGeneration = hold.Generation;
            return true;
        }
    }

    private string KnownCamera(string cameraId)
    {
        if (!_commands.Transports.ContainsKey(cameraId))
        {
            throw new ArgumentException(
                $"There is no controllable camera '{cameraId}' in the configuration.",
                nameof(cameraId));
        }

        return cameraId;
    }

    private SafetyStopOutcome Report(
        string cameraId,
        SafetyStopCause cause,
        SafetyStopDelivery delivery,
        string detail)
    {
        var outcome = new SafetyStopOutcome(cameraId, cause, delivery, detail);
        var name = _commands.Camera(cameraId).Name;
        var message = delivery == SafetyStopDelivery.Delivered
            ? $"{name} stopped: {cause} ({detail})."
            : $"{name} stop ({cause}) was not delivered: {detail}";

        _log.Write(
            delivery == SafetyStopDelivery.Delivered ? LogLevel.Information : LogLevel.Warning,
            "safety.stop",
            message,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["camera"] = cameraId,
                ["cause"] = cause.ToString(),
                ["outcome"] = delivery.ToString(),
                ["detail"] = detail,
            });

        try
        {
            Stopped?.Invoke(this, outcome);
        }
        catch (Exception exception)
        {
            _log.Error(
                "safety.stop.handler-failed",
                $"A safety stop observer threw for {name} ({cause}): {exception.Message}",
                ("camera", cameraId),
                ("cause", cause.ToString()),
                ("outcome", delivery.ToString()),
                ("detail", exception.Message));
        }

        return outcome;
    }

    private static SafetyStopOutcome Skipped(string cameraId, SafetyStopCause cause, string detail) =>
        new(cameraId, cause, SafetyStopDelivery.Skipped, detail);

    private sealed class HoldState
    {
        public bool Active { get; set; }

        public DateTimeOffset Deadline { get; set; }

        public ITimer? Timer { get; set; }

        public long Generation { get; set; }

        public SafetyStopCause? LastCause { get; set; }

        public long LastStoppedGeneration { get; set; } = -1;
    }
}
