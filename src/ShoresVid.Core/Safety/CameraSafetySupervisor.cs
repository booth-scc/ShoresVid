using ShoresVid.Core.Actuation;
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

        foreach (var cameraId in commands.Transports.Keys)
        {
            _switcherInputs[cameraId] = commands.Camera(cameraId).SwitcherInput;
        }

        _switcher.Changed += OnSwitcherChanged;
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

    /// <summary>Stops a held move now. Releasing a move that is already stopped sends nothing.</summary>
    public async Task<SafetyStopOutcome> ReleaseAsync(
        string cameraId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        if (!TakeHold(cameraId))
        {
            return Skipped(cameraId, SafetyStopCause.Released, "no manual move was in flight");
        }

        return await StopAsync(cameraId, SafetyStopCause.Released, cancellationToken)
            .ConfigureAwait(false);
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

        _ = TakeHold(cameraId);

        return await StopCoreAsync(cameraId, cause, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SafetyStopOutcome> StopCoreAsync(
        string cameraId,
        SafetyStopCause cause,
        CancellationToken cancellationToken)
    {
        CommandOutcome outcome;
        try
        {
            outcome = await _commands.StopAsync(cameraId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Report(
                cameraId,
                cause,
                SafetyStopDelivery.Undelivered,
                "the stop was cancelled before it was sent");
        }

        return outcome switch
        {
            CommandOutcome.Applied applied when applied.TransportResults.All(result => result.Succeeded) =>
                Report(cameraId, cause, SafetyStopDelivery.Delivered, "the camera acknowledged the stop"),
            CommandOutcome.Applied applied =>
                Report(
                    cameraId,
                    cause,
                    SafetyStopDelivery.Undelivered,
                    applied.TransportResults.FirstOrDefault(result => !result.Succeeded) is { } failed
                        ? $"the camera did not confirm the stop: {failed.Outcome} — {failed.Detail}"
                        : "the camera did not confirm the stop"),
            CommandOutcome.Refused refused =>
                Report(cameraId, cause, SafetyStopDelivery.Undelivered, refused.Reason),
            _ =>
                Report(cameraId, cause, SafetyStopDelivery.Undelivered, "the stop was not sent"),
        };
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _switcher.Changed -= OnSwitcherChanged;

        lock (_gate)
        {
            foreach (var hold in _holds.Values)
            {
                hold.Active = false;
                hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        return ValueTask.CompletedTask;
    }

    private void OnSwitcherChanged(object? sender, SwitcherSnapshot snapshot)
    {
        if (!snapshot.IsUsable)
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

        if (!previous.IsUsable)
        {
            return;
        }

        foreach (var cameraId in held)
        {
            if (!_switcherInputs.TryGetValue(cameraId, out var input))
            {
                continue;
            }

            var wasOnAir = previous.Live == input || previous.OnAirInputs.Contains(input);
            var isOnAir = snapshot.Live == input || snapshot.OnAirInputs.Contains(input);

            // ADR 0004: a Follow that was started deliberately carries on when its Camera goes
            // Live. It is the operator's manual move that must stop, not the Follow's steering.
            if (!wasOnAir && isOnAir && !_commands.IsFollowing(cameraId))
            {
                StopHeldInBackground(cameraId, SafetyStopCause.WentLive);
            }
            else if (previous.Next == input && snapshot.Next != input)
            {
                StopHeldInBackground(cameraId, SafetyStopCause.NextChanged);
            }
        }
    }

    private void StopHeldInBackground(string cameraId, SafetyStopCause cause)
    {
        if (TakeHold(cameraId))
        {
            _ = StopInBackgroundAsync(cameraId, cause);
        }
    }

    private void OnLeaseExpired(object? state)
    {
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

        if (expired && TakeHold(cameraId))
        {
            _ = StopInBackgroundAsync(cameraId, SafetyStopCause.LeaseLost);
        }
    }

    private async Task StopInBackgroundAsync(string cameraId, SafetyStopCause cause)
    {
        try
        {
            await StopAsync(cameraId, cause).ConfigureAwait(false);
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

    private bool TakeHold(string cameraId)
    {
        lock (_gate)
        {
            if (!_holds.TryGetValue(cameraId, out var hold) || !hold.Active)
            {
                return false;
            }

            hold.Active = false;
            hold.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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

        Stopped?.Invoke(this, outcome);
        return outcome;
    }

    private static SafetyStopOutcome Skipped(string cameraId, SafetyStopCause cause, string detail) =>
        new(cameraId, cause, SafetyStopDelivery.Skipped, detail);

    private sealed class HoldState
    {
        public bool Active { get; set; }

        public DateTimeOffset Deadline { get; set; }

        public ITimer? Timer { get; set; }
    }
}
