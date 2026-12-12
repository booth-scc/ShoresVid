using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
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
    private int _disposed;

    public CameraCommandService(
        ISwitcherState switcher,
        ShoresVidConfig config,
        IAppLog log,
        TimeProvider? timeProvider = null,
        ViscaCameraOptions? transportOptions = null)
        : this(
            switcher,
            Cameras(config),
            Shots(config),
            BuildTransports(config, log, transportOptions),
            log,
            timeProvider)
    {
    }

    internal CameraCommandService(
        ISwitcherState switcher,
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<ShotConfig> shots,
        IReadOnlyDictionary<string, ICameraTransport> transports,
        IAppLog log,
        TimeProvider? timeProvider = null,
        TimeSpan? confirmationLifetime = null)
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
            log);
    }

    /// <summary>The transports and guard bindings the safety supervisor shares; never public.</summary>
    internal IReadOnlyDictionary<string, ICameraTransport> Transports => _transports;

    internal CameraConfig Camera(string cameraId) => _guard.Camera(cameraId);

    internal bool IsFollowing(string cameraId) => _guard.IsFollowing(cameraId);

    internal string? FollowShot(string cameraId) => _guard.FollowShot(cameraId);

    /// <summary>
    /// Tells the guard about a Shot that was just saved, so recall works without a restart. It
    /// moves no camera and bypasses no policy: the next recall is still evaluated normally.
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
    /// following and is Next or Live. It never ends Follow.
    /// </summary>
    public async Task<CommandOutcome> SteerFollowAsync(
        string cameraId,
        int panCounts,
        int tiltCounts,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        var command = new FollowSteer(panCounts, tiltCounts);
        var snapshot = _switcher.Current;
        var decision = _guard.EvaluateFollowSteering(cameraId, panCounts, tiltCounts, snapshot);
        return await ResolveAsync(cameraId, command, decision, snapshot, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Stops Follow without a picture change and without the guard: it removes the binding and sends no camera command.</summary>
    public void StopFollow(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        if (!_guard.EndFollow(cameraId))
        {
            return;
        }

        var camera = _guard.Camera(cameraId);
        _log.Information(
            "actuation.follow.stopped",
            $"{camera.Name} stopped following.",
            ("camera", cameraId),
            ("command", "stop-follow"),
            ("switcher-phase", _switcher.Current.Phase.ToString()),
            ("reason", "the volunteer stopped Follow"),
            ("outcome", "Applied"));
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

        foreach (var transport in _transports.Values.Distinct())
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<CommandOutcome> ResolveAsync(
        string cameraId,
        CameraCommand command,
        GuardDecision decision,
        SwitcherSnapshot snapshot,
        CancellationToken cancellationToken)
    {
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
                if (!await ApplyNudgeAsync(transport, nudge.PanCounts, nudge.TiltCounts, results, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return RefuseDuringApply(cameraId, command, snapshot, transport, "the camera stopped reporting its position");
                }

                if (_guard.EndFollow(cameraId))
                {
                    followNote = $" Follow on {camera.Name} ended: a manual pan/tilt ends Follow.";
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
                    _guard.RetargetFollow(cameraId, nearest?.Id);
                    followNote = nearest is null
                        ? $" Follow is still running on {camera.Name}."
                        : $" Follow is still running on {camera.Name} and now holds the “{nearest.Name}” shot.";
                }

                break;

            case RecallShot recall:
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

                if (_guard.EndFollow(cameraId))
                {
                    followNote = $" Follow on {camera.Name} ended: a shot recall ends Follow.";
                }

                break;

            case StartFollowCommand:
                _guard.BindFollow(cameraId);
                break;

            case FollowSteer steer:
                if (!await ApplyNudgeAsync(transport, steer.PanCounts, steer.TiltCounts, results, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return RefuseDuringApply(cameraId, command, snapshot, transport, "the camera stopped reporting its position");
                }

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
