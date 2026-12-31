using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Actuation;

/// <summary>
/// The only public way to move a Camera. It owns the transports (which are internal to Core) and
/// puts every command through the Actuation guard before anything reaches one. Outcomes and
/// refusals are logged with the camera, the exact command, the switcher phase and the reason.
/// </summary>
public sealed class CameraCommandService : IAsyncDisposable
{
    private readonly ISwitcherState _switcher;
    private readonly IReadOnlyDictionary<string, ICameraTransport> _transports;
    private readonly ActuationGuard _guard;
    private readonly IAppLog _log;
    private readonly Lock _stopGate = new();
    private Func<string, SafetyStopCause, CancellationToken, Task<SafetyStopOutcome>>? _stopWithCause;
    private int _disposed;

    public CameraCommandService(
        ISwitcherState switcher,
        ShoresVidConfig config,
        IAppLog log,
        TimeProvider? timeProvider = null,
        ViscaCameraOptions? transportOptions = null,
        CalibrationSet? calibration = null)
        : this(
            switcher,
            Cameras(config),
            Shots(config),
            BuildTransports(config, log, transportOptions),
            log,
            timeProvider,
            calibration: calibration)
    {
    }

    internal CameraCommandService(
        ISwitcherState switcher,
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<ShotConfig> shots,
        IReadOnlyDictionary<string, ICameraTransport> transports,
        IAppLog log,
        TimeProvider? timeProvider = null,
        TimeSpan? confirmationLifetime = null,
        CalibrationSet? calibration = null)
    {
        ArgumentNullException.ThrowIfNull(switcher);
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(transports);
        ArgumentNullException.ThrowIfNull(log);

        _switcher = switcher;
        _transports = transports;
        _log = log;
        _guard = new ActuationGuard(
            cameras,
            shots,
            transports,
            timeProvider ?? TimeProvider.System,
            confirmationLifetime ?? ActuationGuard.DefaultConfirmationLifetime,
            log,
            calibration);
        _switcher.Changed += OnSwitcherChanged;
        foreach (var transport in _transports.Values.Distinct())
        {
            transport.StateChanged += OnCameraStateChanged;
        }
    }

    /// <summary>The transports and guard bindings the safety supervisor shares; never public.</summary>
    internal IReadOnlyDictionary<string, ICameraTransport> Transports => _transports;

    /// <summary>
    /// Raised after this service has reacted to a Camera link state change. The Follow runtime
    /// observes this seam instead of reaching for the transports, so it owns no transport.
    /// </summary>
    internal event EventHandler<CameraStateChangedEventArgs>? CameraConnectionChanged;

    internal CameraConfig Camera(string cameraId) => _guard.Camera(cameraId);

    /// <summary>The saved Shot the guard currently knows, so Follow reads the same reloaded list.</summary>
    internal ShotConfig? Shot(string shotId) => _guard.Shot(shotId);

    internal bool IsFollowing(string cameraId) => _guard.IsFollowing(cameraId);

    /// <summary>The calibration set the guard checks guarded Follow travel against; null when none is loaded.</summary>
    internal CalibrationSet? Calibration => _guard.Calibration;

    internal IReadOnlyList<string> FollowingCameras => _guard.FollowingCameras;

    internal string? FollowShot(string cameraId) => _guard.FollowShot(cameraId);

    internal ShotSize? FollowShotSize(string cameraId) => _guard.FollowShotSize(cameraId);

    internal FollowEndInfo? LastFollowEnd(string cameraId) => _guard.LastFollowEnd(cameraId);

    /// <summary>
    /// The safety supervisor attaches itself as the owner of Follow stop causes. Without one (the
    /// module used on its own in tests), the service still sends the stop and logs the same event.
    /// </summary>
    internal void SetStopWithCauseHandler(
        Func<string, SafetyStopCause, CancellationToken, Task<SafetyStopOutcome>>? handler)
    {
        lock (_stopGate)
        {
            _stopWithCause = handler;
        }
    }

    internal bool EndFollow(
        string cameraId,
        SafetyStopCause cause,
        string reason,
        bool queueStop = false)
    {
        var snapshot = _switcher.Current;
        return _guard.EndFollow(cameraId, cause, reason, snapshot.Phase.ToString(), queueStop);
    }

    internal IReadOnlyList<string> EndAllFollows(SafetyStopCause cause, string reason)
    {
        var snapshot = _switcher.Current;
        return _guard.EndAllFollows(cause, reason, snapshot.Phase.ToString());
    }

    /// <summary>
    /// Tells the guard about a Shot that was just saved, so recall works without a restart and the
    /// Follow runtime sees the same Shot list on its next tick. It moves no camera and bypasses no
    /// policy: the next recall is still evaluated normally.
    /// </summary>
    public void ReloadShots(IReadOnlyList<ShotConfig> shots) => _guard.ReplaceShots(shots);

    public Task<CommandOutcome> NudgeAsync(
        string cameraId,
        int panCounts,
        int tiltCounts,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(cameraId, CameraCommand.Nudge(panCounts, tiltCounts), cancellationToken);

    public async Task<CommandOutcome> ZoomAsync(
        string cameraId,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(cameraId, CameraCommand.Zoom(zoomCounts), cancellationToken)
            .ConfigureAwait(false);

    public async Task<CommandOutcome> RecallAsync(
        string cameraId,
        string shotId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(cameraId, CameraCommand.Recall(shotId), cancellationToken)
            .ConfigureAwait(false);

    public async Task<CommandOutcome> StopAsync(
        string cameraId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(cameraId, CameraCommand.Stop(), cancellationToken)
            .ConfigureAwait(false);

    public async Task<CommandOutcome> StartFollowAsync(
        string cameraId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(cameraId, CameraCommand.StartFollow(), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>The one operator path: guard first, transport only when the guard allows it.</summary>
    public async Task<CommandOutcome> ExecuteAsync(
        string cameraId,
        CameraCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ArgumentNullException.ThrowIfNull(command);

        var snapshot = _switcher.Current;
        var decision = _guard.Evaluate(cameraId, command, snapshot);
        return await ResolveAsync(cameraId, command, decision, snapshot, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Accepts a single-use confirmation. The token must name the waiting camera and command;
    /// the policy is re-evaluated against the switcher as it is now, not as it was at the prompt.
    /// </summary>
    public async Task<CommandOutcome> ConfirmAsync(
        string token,
        string cameraId,
        CameraCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ArgumentNullException.ThrowIfNull(command);

        var snapshot = _switcher.Current;
        var take = _guard.Take(token, cameraId, command);

        if (take.Kind != ConfirmationTakeKind.Matched)
        {
            LogOutcome(
                "actuation.refused",
                LogLevel.Warning,
                cameraId,
                command,
                snapshot,
                reason: take.Reason,
                outcome: "Refused");
            return new CommandOutcome.Refused(take.Reason);
        }

        LogOutcome(
            "actuation.confirmation.accepted",
            LogLevel.Information,
            cameraId,
            command,
            snapshot,
            reason: "the volunteer confirmed the named command",
            outcome: "Confirmed");

        // A confirmation is a licence for exactly one command. Re-evaluating means a camera that
        // has gone offline or left Next/Live since the prompt is refused rather than moved; a Live
        // prompt skips the second prompt it already answered.
        var decision = _guard.Evaluate(cameraId, command, snapshot, liveAlreadyConfirmed: take.ForLive);
        return await ResolveAsync(cameraId, command, decision, snapshot, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Declines a waiting confirmation. No token, or a token that is not waiting, is a no-op.</summary>
    public void Cancel(string token)
    {
        var request = _guard.Cancel(token);
        if (request is null)
        {
            return;
        }

        LogOutcome(
            "actuation.confirmation.cancelled",
            LogLevel.Information,
            request.CameraId,
            request.Command,
            _switcher.Current,
            reason: "the volunteer cancelled the confirmation",
            outcome: "Cancelled");
    }

    /// <summary>
    /// Follow steering. Exempt from the confirmation (ADR 0004), but only while the Camera is
    /// following, is Next or Live, the switcher is usable, the Camera is online and the target is
    /// inside travel. A refused tick moves nothing and is logged.
    /// </summary>
    public async Task<CommandOutcome> SteerFollowAsync(
        string cameraId,
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        var command = new FollowSteer(panVelocity, tiltVelocity, zoomCounts);
        var snapshot = _switcher.Current;
        var decision = _guard.EvaluateFollowSteering(
            cameraId,
            panVelocity,
            tiltVelocity,
            zoomCounts,
            snapshot);
        return await ResolveAsync(cameraId, command, decision, snapshot, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Steering without an explicit zoom target keeps the current reported zoom position.</summary>
    public Task<CommandOutcome> SteerFollowAsync(
        string cameraId,
        int panVelocity,
        int tiltVelocity,
        CancellationToken cancellationToken = default)
    {
        var zoom = Status(cameraId).LastPosition?.ZoomCounts ?? 0;
        return SteerFollowAsync(cameraId, panVelocity, tiltVelocity, zoom, cancellationToken);
    }

    /// <summary>
    /// Stops Follow always: no confirmation, whatever the switcher or camera state. It ends the
    /// Follow binding and sends the explicit stop with cause VolunteerStop, reporting delivery.
    /// </summary>
    public Task<CommandOutcome> StopFollowAsync(
        string cameraId,
        CancellationToken cancellationToken = default) =>
        StopFollowForCauseAsync(
            cameraId,
            SafetyStopCause.VolunteerStop,
            "the volunteer stopped Follow",
            cancellationToken);

    /// <summary>
    /// Ends Follow with a named cause and sends the explicit stop through the same path as
    /// <see cref="StopFollowAsync"/>. Used by the Follow runtime for a perception fault; always
    /// permitted, no confirmation.
    /// </summary>
    internal async Task<CommandOutcome> StopFollowForCauseAsync(
        string cameraId,
        SafetyStopCause cause,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        if (!_guard.TryCamera(cameraId, out var camera) ||
            camera.Kind != CameraKind.Ptz ||
            !_transports.ContainsKey(cameraId))
        {
            var refusal = camera is null
                ? $"Refused: there is no camera '{cameraId}' in the configuration. Nothing was sent."
                : $"Refused: {camera.Name} is a fixed source, so it has no camera controls. Nothing was sent.";
            return new CommandOutcome.Refused(refusal);
        }

        var phase = _switcher.Current.Phase.ToString();
        var wasFollowing = _guard.EndFollow(
            cameraId,
            cause,
            reason,
            phase,
            queueStop: false);

        if (!wasFollowing)
        {
            return new CommandOutcome.Applied(
                $"Applied: stop Follow on {camera.Name}. It was not following, so no camera command was sent.",
                []);
        }

        var stop = await StopForCauseAsync(cameraId, cause, cancellationToken)
            .ConfigureAwait(false);
        return StopOutcomeToCommand(camera.Name, cause, stop);
    }

    /// <summary>
    /// What the screen may say about one source's control link, without exposing a transport. A
    /// fixed source, or an id that has no transport, comes back with no state and no position.
    /// </summary>
    public CameraStatus Status(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        return _transports.TryGetValue(cameraId, out var transport)
            ? new CameraStatus(cameraId, transport.State, transport.LastPosition)
            : new CameraStatus(cameraId, State: null, LastPosition: null);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _switcher.Changed -= OnSwitcherChanged;
        foreach (var transport in _transports.Values.Distinct())
        {
            transport.StateChanged -= OnCameraStateChanged;
        }

        var phase = _switcher.Current.Phase.ToString();
        foreach (var cameraId in _guard.FollowingCameras)
        {
            if (_guard.EndFollow(
                    cameraId,
                    SafetyStopCause.Quit,
                    "ShoresVid is closing",
                    phase,
                    queueStop: false))
            {
                await StopForCauseAsync(cameraId, SafetyStopCause.Quit, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        foreach (var transport in _transports.Values.Distinct())
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void OnCameraStateChanged(object? sender, CameraStateChangedEventArgs change)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (change.Current == CameraConnectionState.Offline &&
            sender is ICameraTransport transport)
        {
            var cameraId = transport.CameraId;
            if (_guard.IsFollowing(cameraId) &&
                _guard.EndFollow(
                    cameraId,
                    SafetyStopCause.Offline,
                    "the camera went offline",
                    _switcher.Current.Phase.ToString(),
                    queueStop: false))
            {
                DispatchStopForCause(cameraId, SafetyStopCause.Offline);
            }
        }

        CameraConnectionChanged?.Invoke(this, change);
    }

    /// <summary>
    /// Switcher changes end Follow immediately: a Camera left off Next/Live stops with
    /// LeftNextOrLive, and an unknown or disconnected switcher stops every Follow with
    /// SwitcherUnknown. The safety supervisor, when attached, owns the stop and its notice.
    /// </summary>
    private void OnSwitcherChanged(object? sender, SwitcherSnapshot snapshot)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        foreach (var cameraId in _guard.FollowingCameras)
        {
            if (!snapshot.IsUsable)
            {
                EndFollowAndStop(
                    cameraId,
                    SafetyStopCause.SwitcherUnknown,
                    "the switcher state is unknown or disconnected",
                    snapshot);
                continue;
            }

            if (_guard.TryCamera(cameraId, out var camera) &&
                !ActuationGuard.IsOnNextOrLive(snapshot, camera.SwitcherInput))
            {
                EndFollowAndStop(
                    cameraId,
                    SafetyStopCause.LeftNextOrLive,
                    "it is no longer on Next or Live after a Cut or staging change",
                    snapshot);
            }
        }
    }

    private void EndFollowAndStop(
        string cameraId,
        SafetyStopCause cause,
        string reason,
        SwitcherSnapshot snapshot)
    {
        if (!_guard.EndFollow(cameraId, cause, reason, snapshot.Phase.ToString(), queueStop: false))
        {
            return;
        }

        DispatchStopForCause(cameraId, cause);
    }

    /// <summary>
    /// Starts a cause-initiated stop without blocking its event handler, but observes the task so
    /// a thrown handler or transport is reported as an Undelivered stop instead of vanishing.
    /// </summary>
    private void DispatchStopForCause(string cameraId, SafetyStopCause cause) =>
        _ = ObserveStopForCauseAsync(cameraId, cause);

    private async Task ObserveStopForCauseAsync(string cameraId, SafetyStopCause cause)
    {
        try
        {
            await StopForCauseAsync(cameraId, cause, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var camera = _guard.TryCamera(cameraId, out var cameraConfig) ? cameraConfig : null;
            var outcome = new SafetyStopOutcome(
                cameraId,
                cause,
                SafetyStopDelivery.Undelivered,
                $"the cause stop failed before reporting: {exception.Message}");
            LogSafetyStop(cameraId, camera, cause, outcome);
        }
    }

    private async Task<CommandOutcome> ResolveAsync(
        string cameraId,
        CameraCommand command,
        GuardDecision decision,
        SwitcherSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        // A command evaluation may have pruned Follows left behind by a Cut or staging change.
        await StopEndedFollowsAsync(cancellationToken).ConfigureAwait(false);

        switch (decision)
        {
            case GuardDecision.Refuse refuse:
                LogOutcome(
                    "actuation.refused",
                    LogLevel.Warning,
                    cameraId,
                    command,
                    snapshot,
                    reason: refuse.Reason,
                    outcome: "Refused");
                return new CommandOutcome.Refused(refuse.Reason);

            case GuardDecision.Confirm confirm:
                LogOutcome(
                    "actuation.confirmation.requested",
                    LogLevel.Information,
                    cameraId,
                    command,
                    snapshot,
                    reason: "the camera is on Live and needs a second confirmation",
                    outcome: "NeedsConfirmation");
                return new CommandOutcome.NeedsConfirmation(confirm.Request);

            default:
                return await ApplyAsync(cameraId, command, snapshot, cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    private async Task<CommandOutcome> ApplyAsync(
        string cameraId,
        CameraCommand command,
        SwitcherSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var camera = _guard.Camera(cameraId);
        var transport = _transports[cameraId];
        var shot = command is RecallShot recallCommand ? _guard.Shot(recallCommand.ShotId) : null;
        var results = new List<CameraMoveResult>();
        var followNote = string.Empty;

        switch (command)
        {
            case StopCamera:
                results.Add(await transport.StopAsync(cancellationToken).ConfigureAwait(false));
                break;

            case PanTiltNudge nudge:
                if (_guard.EndFollow(
                        cameraId,
                        SafetyStopCause.VolunteerStop,
                        "a manual pan/tilt move ends Follow",
                        snapshot.Phase.ToString(),
                        queueStop: false))
                {
                    await StopForCauseAsync(cameraId, SafetyStopCause.VolunteerStop, cancellationToken)
                        .ConfigureAwait(false);
                    followNote = $" Follow on {camera.Name} ended: a manual pan/tilt ends Follow.";
                }

                if (!await ApplyNudgeAsync(transport, nudge.PanCounts, nudge.TiltCounts, results, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return RefuseDuringApply(cameraId, command, snapshot, transport, "the camera stopped reporting its position");
                }

                break;

            case ZoomStep zoom:
                var zoomTarget = transport.LastPosition is { } beforeZoom
                    ? beforeZoom.ZoomCounts + zoom.ZoomCounts
                    : (int?)null;

                if (!await ApplyZoomAsync(transport, zoom.ZoomCounts, results, cancellationToken).ConfigureAwait(false))
                {
                    return RefuseDuringApply(cameraId, command, snapshot, transport, "the camera stopped reporting its position");
                }

                if (_guard.IsFollowing(cameraId))
                {
                    var nearest = zoomTarget is { } target
                        ? _guard.NearestShot(cameraId, target)
                        : null;
                    _guard.RetargetFollow(cameraId, nearest);
                    followNote = nearest switch
                    {
                        null =>
                            $" Follow is still running on {camera.Name}; no saved shot is near the new zoom, " +
                            "so the shot size is unchanged.",
                        { Size: null } =>
                            $" Follow is still running on {camera.Name}; the nearest shot “{nearest.Name}” has no " +
                            "declared size, so the shot size is unchanged.",
                        _ =>
                            $" Follow is still running on {camera.Name} and will now hold the " +
                            $"{ShotSizeWords.Key(nearest.Size!.Value)} shot (“{nearest.Name}”).",
                    };
                }

                break;

            case RecallShot recall:
                if (_guard.EndFollow(
                        cameraId,
                        SafetyStopCause.VolunteerStop,
                        "a shot recall ends Follow",
                        snapshot.Phase.ToString(),
                        queueStop: false))
                {
                    await StopForCauseAsync(cameraId, SafetyStopCause.VolunteerStop, cancellationToken)
                        .ConfigureAwait(false);
                    followNote = $" Follow on {camera.Name} ended: a shot recall ends Follow.";
                }

                var panTilt = await transport.MoveToAsync(
                    (ushort)shot!.PanCounts!.Value,
                    (ushort)shot.TiltCounts!.Value,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                results.Add(panTilt);

                if (panTilt.Succeeded)
                {
                    results.Add(await transport.ZoomToAsync(
                        (ushort)shot.ZoomCounts!.Value,
                        cancellationToken).ConfigureAwait(false));
                }

                break;

            case StartFollowCommand:
                _guard.BindFollow(cameraId);
                break;

            case FollowSteer steer:
                results.Add(await transport.FollowSteerAsync(
                    steer.PanVelocity,
                    steer.TiltVelocity,
                    steer.ZoomCounts,
                    cancellationToken).ConfigureAwait(false));
                break;
        }

        var message = $"Applied: {CommandText.Volunteer(command, camera.Name, shot)}.";
        if (results.FirstOrDefault(result => !result.Succeeded) is { Outcome: not CameraMoveOutcome.Completed } failed)
        {
            message += $" The camera did not confirm the move: {failed.Outcome} — {failed.Detail}.";
        }

        message += followNote;

        var reason = command switch
        {
            StopCamera => "a stop is always permitted",
            FollowSteer => "Follow steering is exempt from the confirmation",
            StartFollowCommand => "Follow was bound to the camera",
            _ => "the camera is on Next, or the confirmation allowed the Live move",
        };

        _log.Information(
            "actuation.applied",
            message,
            ("camera", cameraId),
            ("command", CommandText.Exact(command)),
            ("switcher-phase", snapshot.Phase.ToString()),
            ("reason", reason),
            ("outcome", "Applied"),
            ("transport-result", results.Count == 0
                ? "none"
                : string.Join(",", results.Select(result => result.Outcome.ToString()))));

        return new CommandOutcome.Applied(message, results);
    }

    private async Task StopEndedFollowsAsync(CancellationToken cancellationToken)
    {
        foreach (var ended in _guard.TakeEndedFollows())
        {
            await StopForCauseAsync(ended.CameraId, ended.Cause, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<SafetyStopOutcome> StopForCauseAsync(
        string cameraId,
        SafetyStopCause cause,
        CancellationToken cancellationToken)
    {
        Func<string, SafetyStopCause, CancellationToken, Task<SafetyStopOutcome>>? handler;
        lock (_stopGate)
        {
            handler = _stopWithCause;
        }

        if (handler is not null)
        {
            return await handler(cameraId, cause, cancellationToken).ConfigureAwait(false);
        }

        if (!_guard.TryCamera(cameraId, out var camera) ||
            camera.Kind != CameraKind.Ptz ||
            !_transports.TryGetValue(cameraId, out var transport))
        {
            var refused = new SafetyStopOutcome(
                cameraId,
                cause,
                SafetyStopDelivery.Undelivered,
                "there is no camera connection to send the stop through");
            LogSafetyStop(cameraId, camera, cause, refused);
            return refused;
        }

        CameraMoveResult result;
        try
        {
            result = await transport.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = new CameraMoveResult(CameraMoveOutcome.Failed, $"the stop threw: {exception.Message}");
        }

        var delivered = result.Succeeded;
        var stopOutcome = new SafetyStopOutcome(
            cameraId,
            cause,
            delivered ? SafetyStopDelivery.Delivered : SafetyStopDelivery.Undelivered,
            delivered
                ? "the camera acknowledged the stop"
                : $"the camera did not confirm the stop: {result.Outcome} — {result.Detail}");
        LogSafetyStop(cameraId, camera, cause, stopOutcome);
        return stopOutcome;
    }

    private void LogSafetyStop(
        string cameraId,
        CameraConfig? camera,
        SafetyStopCause cause,
        SafetyStopOutcome outcome)
    {
        var name = camera?.Name ?? cameraId;
        var message = outcome.Delivery == SafetyStopDelivery.Delivered
            ? $"{name} stopped: {cause} ({outcome.Detail})."
            : $"{name} stop ({cause}) was not delivered: {outcome.Detail}";
        _log.Write(
            outcome.Delivery == SafetyStopDelivery.Delivered ? LogLevel.Information : LogLevel.Warning,
            "safety.stop",
            message,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["camera"] = cameraId,
                ["cause"] = cause.ToString(),
                ["outcome"] = outcome.Delivery.ToString(),
                ["detail"] = outcome.Detail,
            });
    }

    private static CommandOutcome StopOutcomeToCommand(
        string cameraName,
        SafetyStopCause cause,
        SafetyStopOutcome outcome)
    {
        var delivered = outcome.Delivery == SafetyStopDelivery.Delivered;
        var result = delivered
            ? new CameraMoveResult(CameraMoveOutcome.Completed, outcome.Detail)
            : new CameraMoveResult(CameraMoveOutcome.Failed, outcome.Detail);
        var message = delivered
            ? $"Applied: stop Follow on {cameraName} ({cause}). {cameraName} stopped: the camera acknowledged the stop."
            : $"Applied: stop Follow on {cameraName} ({cause}). The camera did not confirm the stop: {outcome.Detail}.";
        return new CommandOutcome.Applied(message, [result], cause, outcome.Delivery);
    }

    private CommandOutcome RefuseDuringApply(
        string cameraId,
        CameraCommand command,
        SwitcherSnapshot snapshot,
        ICameraTransport transport,
        string reason)
    {
        var camera = _guard.Camera(cameraId);
        var text =
            $"Refused: {CommandText.Volunteer(command, camera.Name, shot: null)} — {reason}; " +
            $"the camera is {transport.State}. Nothing was sent.";
        LogOutcome(
            "actuation.refused",
            LogLevel.Warning,
            cameraId,
            command,
            snapshot,
            reason: text,
            outcome: "Refused");
        return new CommandOutcome.Refused(text);
    }

    private static async Task<bool> ApplyNudgeAsync(
        ICameraTransport transport,
        int panCounts,
        int tiltCounts,
        List<CameraMoveResult> results,
        CancellationToken cancellationToken)
    {
        if (transport.LastPosition is not { } position)
        {
            return false;
        }

        if (!CameraRanges.TryAdd(position.PanCounts, panCounts, out var pan) ||
            !CameraRanges.TryAdd(position.TiltCounts, tiltCounts, out var tilt))
        {
            return false;
        }

        results.Add(await transport.MoveToAsync(
            pan,
            tilt,
            cancellationToken: cancellationToken).ConfigureAwait(false));
        return true;
    }

    private static async Task<bool> ApplyZoomAsync(
        ICameraTransport transport,
        int zoomCounts,
        List<CameraMoveResult> results,
        CancellationToken cancellationToken)
    {
        if (transport.LastPosition is not { } position)
        {
            return false;
        }

        if (!CameraRanges.TryAdd(position.ZoomCounts, zoomCounts, out var zoom))
        {
            return false;
        }

        results.Add(await transport.ZoomToAsync(
            zoom,
            cancellationToken).ConfigureAwait(false));
        return true;
    }

    private void LogOutcome(
        string eventName,
        LogLevel level,
        string cameraId,
        CameraCommand command,
        SwitcherSnapshot snapshot,
        string reason,
        string outcome) =>
        _log.Write(
            level,
            eventName,
            $"{outcome}: {CommandText.Exact(command)} on {cameraId} — {reason}",
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["camera"] = cameraId,
                ["command"] = CommandText.Exact(command),
                ["switcher-phase"] = snapshot.Phase.ToString(),
                ["reason"] = reason,
                ["outcome"] = outcome,
            });

    private static IReadOnlyList<CameraConfig> Cameras(ShoresVidConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.Cameras;
    }

    private static IReadOnlyList<ShotConfig> Shots(ShoresVidConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.Shots;
    }

    private static IReadOnlyDictionary<string, ICameraTransport> BuildTransports(
        ShoresVidConfig config,
        IAppLog log,
        ViscaCameraOptions? options)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(log);

        var transports = new Dictionary<string, ICameraTransport>(StringComparer.Ordinal);
        foreach (var camera in config.Cameras)
        {
            if (camera.Kind != CameraKind.Ptz)
            {
                continue;
            }

            transports[camera.Id] = new ViscaCameraTransport(
                camera.Id,
                camera.Host,
                log,
                options);
        }

        return transports;
    }
}
