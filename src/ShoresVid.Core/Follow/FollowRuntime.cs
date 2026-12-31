using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Follow;

/// <summary>
/// The Core Follow runtime: one session per following Camera, at most two at once (Handoff is two
/// manual actions). Start checks every prerequisite before the guard binds Follow and starts
/// perception only when the guard applies; a Live or Next==Live start goes through the guard's
/// confirmation and begins only on Confirm. Each 10 Hz tick takes the latest observation or none,
/// steps the ported controller, converts to signed pan/tilt velocity codes and absolute zoom
/// counts, and sends them only through <see cref="CameraCommandService.SteerFollowAsync"/>. Lost
/// and a stale/missing Picture hold the pose and zoom with an explicit stop; a perception fault,
/// offline Camera or unusable switcher fails closed; the guard's causes end the session and stop
/// the Camera. No runtime session starts or stops automatically except leaving Next/Live.
/// </summary>
public sealed class FollowRuntime : IFollowRuntime
{
    public static readonly TimeSpan DefaultFrameStaleAfter = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromMilliseconds(100);

    private readonly IReadOnlyList<CameraConfig> _orderedCameras;
    private readonly Dictionary<string, CameraConfig> _cameras;
    private readonly Dictionary<string, ShotConfig> _shots;
    private readonly ISwitcherState _switcher;
    private readonly CameraCommandService _commands;
    private readonly IPerceptionPort _perception;
    private readonly Func<string, PreviewFrameTap?> _frameTapForCamera;
    private readonly CalibrationSet? _calibration;
    private readonly IAppLog _log;
    private readonly TimeProvider _clock;
    private readonly FramingRule _baseRule;
    private readonly ControllerOptions _controllerOptions;
    private readonly TrackerOptions _trackerOptions;
    private readonly TimeSpan _frameStaleAfter;
    private readonly TimeSpan _tickInterval;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FollowCameraState> _states = new(StringComparer.Ordinal);
    private int _disposed;

    public FollowRuntime(
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<ShotConfig> shots,
        ISwitcherState switcher,
        CameraCommandService commands,
        IPerceptionPort perception,
        Func<string, PreviewFrameTap?> frameTapForCamera,
        CalibrationSet? calibration,
        IAppLog log,
        TimeProvider? timeProvider = null,
        FramingRule? framingRule = null,
        ControllerOptions? controllerOptions = null,
        TrackerOptions? trackerOptions = null,
        TimeSpan? frameStaleAfter = null,
        TimeSpan? tickInterval = null)
    {
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(switcher);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(perception);
        ArgumentNullException.ThrowIfNull(frameTapForCamera);
        ArgumentNullException.ThrowIfNull(log);

        _orderedCameras = cameras.ToArray();
        _cameras = _orderedCameras.ToDictionary(camera => camera.Id, StringComparer.Ordinal);
        _shots = shots.ToDictionary(shot => shot.Id, StringComparer.Ordinal);
        _switcher = switcher;
        _commands = commands;
        _perception = perception;
        _frameTapForCamera = frameTapForCamera;
        _calibration = calibration;
        _log = log;
        _clock = timeProvider ?? TimeProvider.System;
        _baseRule = framingRule ?? FramingRule.Default;
        _controllerOptions = controllerOptions ?? new ControllerOptions();
        _trackerOptions = trackerOptions ?? TrackerOptions.Default;
        _frameStaleAfter = frameStaleAfter ?? DefaultFrameStaleAfter;
        _tickInterval = tickInterval ?? DefaultTickInterval;

        if (_frameStaleAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(frameStaleAfter), "The Picture staleness window must be positive.");
        }

        if (_tickInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(tickInterval), "The Follow tick interval must be positive.");
        }

        _switcher.Changed += OnSwitcherChanged;
        foreach (var transport in _commands.Transports.Values.Distinct())
        {
            transport.StateChanged += OnCameraStateChanged;
        }
    }

    public FollowCameraState Snapshot(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        lock (_gate)
        {
            return _states.TryGetValue(cameraId, out var state) ? state : FollowCameraState.Off(cameraId);
        }
    }

    public IReadOnlyList<FollowCameraState> Snapshots
    {
        get
        {
            lock (_gate)
            {
                return _orderedCameras
                    .Select(camera => _states.TryGetValue(camera.Id, out var state)
                        ? state
                        : FollowCameraState.Off(camera.Id))
                    .ToArray();
            }
        }
    }

    public IReadOnlyList<string> FollowingCameras
    {
        get
        {
            lock (_gate)
            {
                return _orderedCameras
                    .Where(camera => _sessions.TryGetValue(camera.Id, out var session) && session.IsActive)
                    .Select(camera => camera.Id)
                    .ToArray();
            }
        }
    }

    public async Task<CommandOutcome> StartAsync(
        string cameraId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!TryCheckStart(cameraId, out var candidate, out var refusal))
        {
            return RefuseStart(cameraId, refusal!);
        }

        CommandOutcome outcome;
        try
        {
            outcome = await _commands.StartFollowAsync(cameraId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return RefuseStart(
                cameraId,
                $"Refused: Follow on {candidate!.Camera.Name} could not start: {exception.Message}",
                candidate!.Setup);
        }

        if (outcome is CommandOutcome.NeedsConfirmation)
        {
            MarkWaitingForConfirmation(candidate!);
            return outcome;
        }

        if (outcome is CommandOutcome.Applied)
        {
            try
            {
                BeginSession(candidate!);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _log.Error(
                    "follow.start.failed",
                    $"{candidate!.Camera.Name} Follow could not start: {exception.Message}",
                    ("camera", cameraId),
                    ("state", nameof(FollowState.Unavailable)),
                    ("reason", exception.Message),
                    ("outcome", "Faulted"));
                try
                {
                    await _commands.StopFollowAsync(cameraId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception stopException) when (stopException is not OutOfMemoryException)
                {
                    _log.Error(
                        "follow.stop.failed",
                        $"{candidate!.Camera.Name} Follow could not be stopped after a failed start: {stopException.Message}",
                        ("camera", cameraId),
                        ("state", nameof(FollowState.Stopped)),
                        ("reason", stopException.Message),
                        ("outcome", "Undelivered"));
                }

                return RefuseStart(
                    cameraId,
                    $"Refused: Follow on {candidate!.Camera.Name} could not start: {exception.Message}",
                    candidate!.Setup);
            }

            return outcome;
        }

        return RefuseStart(cameraId, outcome.Message, candidate!.Setup);
    }

    public async Task<CommandOutcome> ConfirmStartAsync(
        string token,
        string cameraId,
        CameraCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ArgumentNullException.ThrowIfNull(command);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!TryCheckStart(cameraId, out var candidate, out var refusal))
        {
            return RefuseStart(cameraId, refusal!);
        }

        CommandOutcome outcome;
        try
        {
            outcome = await _commands.ConfirmAsync(token, cameraId, command, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return RefuseStart(
                cameraId,
                $"Refused: Follow on {candidate!.Camera.Name} could not start: {exception.Message}",
                candidate!.Setup);
        }

        if (outcome is CommandOutcome.Applied)
        {
            try
            {
                BeginSession(candidate!);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _log.Error(
                    "follow.start.failed",
                    $"{candidate!.Camera.Name} Follow could not start: {exception.Message}",
                    ("camera", cameraId),
                    ("state", nameof(FollowState.Unavailable)),
                    ("reason", exception.Message),
                    ("outcome", "Faulted"));
                try
                {
                    await _commands.StopFollowAsync(cameraId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception stopException) when (stopException is not OutOfMemoryException)
                {
                    _log.Error(
                        "follow.stop.failed",
                        $"{candidate!.Camera.Name} Follow could not be stopped after a failed start: {stopException.Message}",
                        ("camera", cameraId),
                        ("state", nameof(FollowState.Stopped)),
                        ("reason", stopException.Message),
                        ("outcome", "Undelivered"));
                }

                return RefuseStart(
                    cameraId,
                    $"Refused: Follow on {candidate!.Camera.Name} could not start: {exception.Message}",
                    candidate!.Setup);
            }

            return outcome;
        }

        if (outcome is CommandOutcome.NeedsConfirmation)
        {
            return outcome;
        }

        return RefuseStart(cameraId, outcome.Message, candidate!.Setup);
    }

    public void CancelStart(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _commands.Cancel(token);
    }

    public async Task<CommandOutcome> StopAsync(
        string cameraId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        Session? session;
        lock (_gate)
        {
            _sessions.TryGetValue(cameraId, out session);
        }

        var endedHere = session is not null && TryEndSession(session);
        var priorEnd = endedHere && !_commands.IsFollowing(cameraId)
            ? _commands.LastFollowEnd(cameraId)
            : null;
        if (endedHere)
        {
            DisposeSessionResources(session!);
            lock (_gate)
            {
                _sessions.Remove(cameraId);
            }
        }

        CommandOutcome outcome;
        try
        {
            outcome = await _commands.StopFollowAsync(cameraId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Error(
                "follow.stop.failed",
                $"{cameraId} Follow stop failed: {exception.Message}",
                ("camera", cameraId),
                ("state", nameof(FollowState.Stopped)),
                ("reason", exception.Message),
                ("outcome", "Undelivered"));
            if (endedHere && session is not null)
            {
                MarkStopped(session, SafetyStopCause.VolunteerStop, "the volunteer stopped Follow");
                LogStopped(session, SafetyStopCause.VolunteerStop, "the volunteer stopped Follow", null);
            }

            return new CommandOutcome.Refused(
                $"Refused: Follow on {cameraId} could not be stopped: {exception.Message}");
        }

        if (endedHere && session is not null)
        {
            var cause = outcome.Cause ?? priorEnd?.Cause ?? SafetyStopCause.VolunteerStop;
            var reason = priorEnd?.Reason ?? cause switch
            {
                SafetyStopCause.VolunteerStop => "the volunteer stopped Follow",
                _ => outcome.Message,
            };
            MarkStopped(session, cause, reason);
            LogStopped(session, cause, reason, outcome.Delivery?.ToString());
        }
        else if (session is null &&
                 outcome is CommandOutcome.Applied applied &&
                 applied.Cause is { } guardCause)
        {
            lock (_gate)
            {
                if (_states.TryGetValue(cameraId, out var current))
                {
                    _states[cameraId] = current with
                    {
                        State = FollowState.Stopped,
                        StopCause = guardCause,
                        Reason = "the volunteer stopped Follow",
                    };
                }
            }
        }

        return outcome;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        _switcher.Changed -= OnSwitcherChanged;
        foreach (var transport in _commands.Transports.Values.Distinct())
        {
            transport.StateChanged -= OnCameraStateChanged;
        }

        List<Session> sessions;
        lock (_gate)
        {
            sessions = _sessions.Values.ToList();
            _sessions.Clear();
        }

        const string quitReason = "ShoresVid is closing";
        foreach (var session in sessions)
        {
            if (!TryEndSession(session))
            {
                continue;
            }

            DisposeSessionResources(session);
            session.State = FollowState.Stopped;
            session.StopCause = SafetyStopCause.Quit;
            session.Reason = quitReason;
            StoreState(session, FollowState.Stopped, quitReason, SafetyStopCause.Quit);
            LogStopped(session, SafetyStopCause.Quit, quitReason, null);
        }

        return ValueTask.CompletedTask;
    }

    private bool TryCheckStart(
        string cameraId,
        out StartCandidate? candidate,
        out string? refusal)
    {
        candidate = null;
        if (!_cameras.TryGetValue(cameraId, out var camera))
        {
            refusal = $"Refused: there is no camera '{cameraId}' in the configuration. Nothing was sent.";
            return false;
        }

        if (camera.Kind != CameraKind.Ptz)
        {
            refusal = $"Refused: {camera.Name} is a fixed source, so Follow is not available. Nothing was sent.";
            return false;
        }

        lock (_gate)
        {
            if (_sessions.ContainsKey(cameraId))
            {
                refusal = $"Refused: Follow is already running on {camera.Name}. Nothing was sent.";
                return false;
            }

            if (_sessions.Count >= 2)
            {
                refusal =
                    $"Refused: Follow on {camera.Name} cannot start because two Cameras are already " +
                    "following; Handoff is two manual actions. Nothing was sent.";
                return false;
            }
        }

        if (!_switcher.Current.IsUsable)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the switcher state is unknown " +
                "or disconnected. Nothing was sent.";
            return false;
        }

        var status = _commands.Status(cameraId);
        if (status.State is null)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the Camera has no control link. Nothing was sent.";
            return false;
        }

        if (status.State != CameraConnectionState.Online)
        {
            refusal = status.State == CameraConnectionState.Offline
                ? $"Refused: Follow on {camera.Name} cannot start because the Camera is offline. Nothing was sent."
                : $"Refused: Follow on {camera.Name} cannot start because the Camera is still connecting. Nothing was sent.";
            return false;
        }

        if (status.LastPosition is not { } position)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the Camera has not reported its position. Nothing was sent.";
            return false;
        }

        if (_calibration is null)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because no calibration is loaded. Nothing was sent.";
            return false;
        }

        var calibration = _calibration.Find(cameraId);
        if (calibration is null)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the Camera has no calibration entry. Nothing was sent.";
            return false;
        }

        if (!CameraSetup.TryFromCalibration(calibration, out var setup, out var readiness))
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the calibration cannot drive it " +
                $"({readiness}). Nothing was sent.";
            return false;
        }

        PreviewFrameTap? tap;
        try
        {
            tap = _frameTapForCamera(cameraId);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the Picture tap failed: {exception.Message}. Nothing was sent.";
            return false;
        }

        if (tap is null)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because there is no Picture receiver for it. Nothing was sent.";
            return false;
        }

        bool pictureFresh;
        try
        {
            pictureFresh = tap.HasFreshFrame(_frameStaleAfter);
        }
        catch (ObjectDisposedException)
        {
            pictureFresh = false;
        }

        if (!pictureFresh)
        {
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because the Picture is not receiving frames " +
                $"(no fresh Preview within {_frameStaleAfter.TotalSeconds:0.#} s). Nothing was sent.";
            return false;
        }

        var availability = _perception.Availability;
        if (!availability.IsReady)
        {
            var detail = availability.Status == PerceptionStatus.WarmingUp
                ? "perception is still warming up"
                : availability.Message;
            refusal =
                $"Refused: Follow on {camera.Name} cannot start because {detail} " +
                $"({availability.Status}). Nothing was sent.";
            return false;
        }

        candidate = new StartCandidate(camera, setup!, position, tap);
        refusal = null;
        return true;
    }

    private CommandOutcome RefuseStart(string cameraId, string reason, CameraSetup? setup = null)
    {
        if (_cameras.TryGetValue(cameraId, out _))
        {
            lock (_gate)
            {
                if (!_sessions.ContainsKey(cameraId))
                {
                    var estimatedFields = setup?.EstimatedFields ?? [];
                    var horizon = setup is null
                        ? ((TimeSpan Horizon, string Basis)?)null
                        : _controllerOptions.ResolvePredictionHorizon(setup.CommandToMotion);
                    _states[cameraId] = new FollowCameraState(
                        cameraId,
                        FollowState.Unavailable,
                        null,
                        setup?.IsEstimated ?? false,
                        estimatedFields,
                        reason,
                        null,
                        null,
                        horizon?.Horizon,
                        horizon?.Basis,
                        null,
                        null);
                }
            }
        }

        _log.Write(
            LogLevel.Warning,
            "follow.start.refused",
            reason,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["camera"] = cameraId,
                ["state"] = nameof(FollowState.Unavailable),
                ["reason"] = reason,
                ["outcome"] = "Refused",
                ["estimated"] = setup?.IsEstimated ?? false,
                ["estimated-fields"] = FormatEstimatedFields(setup?.EstimatedFields ?? []),
                ["horizon-basis"] = setup is null
                    ? null
                    : _controllerOptions.ResolvePredictionHorizon(setup.CommandToMotion).Basis,
            });
        return new CommandOutcome.Refused(reason);
    }

    private void MarkWaitingForConfirmation(StartCandidate candidate)
    {
        var horizon = _controllerOptions.ResolvePredictionHorizon(candidate.Setup.CommandToMotion);
        lock (_gate)
        {
            if (!_sessions.ContainsKey(candidate.Camera.Id))
            {
                _states[candidate.Camera.Id] = new FollowCameraState(
                    candidate.Camera.Id,
                    FollowState.Off,
                    null,
                    candidate.Setup.IsEstimated,
                    candidate.Setup.EstimatedFields,
                    "waiting for the volunteer to confirm Follow on Live",
                    null,
                    null,
                    horizon.Horizon,
                    horizon.Basis,
                    null,
                    null);
            }
        }
    }

    private void BeginSession(StartCandidate candidate)
    {
        var cameraId = candidate.Camera.Id;
        var guardSize = _commands.FollowShotSize(cameraId);
        var shotSize = guardSize ?? ShotSize.Waist;
        var rule = guardSize is not null ? _baseRule.ForShotSize(guardSize.Value) : _baseRule;
        var controller = new FramingController(
            rule,
            candidate.Setup,
            candidate.Setup.PoseFromPosition(candidate.Position),
            _controllerOptions);
        var tracker = new PersonTracker(_trackerOptions);
        var session = new Session(
            candidate.Camera,
            candidate.Setup,
            candidate.Tap,
            controller,
            tracker,
            rule,
            shotSize,
            _clock.GetTimestamp(),
            _commands.FollowShot(cameraId),
            guardSize);

        var started = false;
        try
        {
            _perception.StartFollowing(candidate.Tap);
            started = true;
            lock (_gate)
            {
                _sessions[cameraId] = session;
                _states[cameraId] = BuildState(session, FollowState.Following, null, null);
            }

            session.Timer = _clock.CreateTimer(
                OnSessionTimer,
                session,
                _tickInterval,
                _tickInterval);
        }
        catch
        {
            lock (_gate)
            {
                _sessions.Remove(cameraId);
            }

            session.Timer?.Dispose();
            session.Timer = null;
            if (started)
            {
                try
                {
                    _perception.StopFollowing(cameraId);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _log.Warning(
                        "follow.perception.stop-failed",
                        $"{candidate.Camera.Name} perception could not be stopped after a failed Follow start: {exception.Message}",
                        ("camera", cameraId),
                        ("state", nameof(FollowState.Unavailable)),
                        ("reason", exception.Message),
                        ("outcome", "Failed"));
                }
            }

            throw;
        }

        LogStarted(session);
    }

    private void OnSessionTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            state is not Session session ||
            !session.IsActive)
        {
            return;
        }

        _ = RunSessionTickAsync(session);
    }

    private async Task RunSessionTickAsync(Session session)
    {
        if (!await session.TickGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await TickAsync(session).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await HandleTickExceptionAsync(session, exception).ConfigureAwait(false);
        }
        finally
        {
            session.TickGate.Release();
        }
    }

    private async Task TickAsync(Session session)
    {
        if (!session.IsActive || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (!_commands.IsFollowing(session.CameraId))
        {
            EndSessionExternally(session);
            return;
        }

        var perceptionStatus = _perception.CameraStatus(session.CameraId);
        if (perceptionStatus.State == PerceptionCameraState.Faulted)
        {
            await EndForPerceptionFaultAsync(
                session,
                perceptionStatus.Reason ?? "perception faulted").ConfigureAwait(false);
            return;
        }

        UpdateShotSize(session);

        var elapsedTicks = _clock.GetTimestamp() - session.StartTimestamp;
        var timestamp = TimeSpan.FromSeconds((double)elapsedTicks / _clock.TimestampFrequency);

        var pictureFresh = session.Tap.HasFreshFrame(_frameStaleAfter);
        IReadOnlyList<PersonObservation>? observations = null;
        if (pictureFresh)
        {
            observations = _perception.LatestObservations(session.CameraId);
        }

        FramingCommand command;
        string? lostReason = null;
        var reacquired = false;

        if (observations is null)
        {
            session.Tracker.Update(null, session.FramingPoint, timestamp);
            command = session.Controller.Step(null, timestamp);
            lostReason = !pictureFresh
                ? $"the Picture is stale or missing (no fresh Preview within {_frameStaleAfter.TotalSeconds:0.#} s)"
                : perceptionStatus.Reason ?? "no fresh observation (stale or missing Picture)";
        }
        else
        {
            var update = session.Tracker.Update(observations, session.FramingPoint, timestamp);
            if (update.Observation is { } target)
            {
                command = session.Controller.Step(target, timestamp);
                if (session.State == FollowState.Lost || update.Reacquired)
                {
                    reacquired = true;
                }
            }
            else
            {
                command = session.Controller.Step(null, timestamp);
                lostReason = update.State == TrackerState.Unbound
                    ? "no confident complete person is visible to bind Follow"
                    : update.Ambiguous
                        ? "the bound person could not be identified unambiguously (Lost)"
                        : "the bound person is not in the Picture (Lost)";
            }
        }

        if (!session.IsActive)
        {
            return;
        }

        if (lostReason is not null)
        {
            MarkLost(session, lostReason);
        }
        else if (reacquired)
        {
            MarkReacquired(session);
        }
        else
        {
            PublishActiveState(session);
        }

        if (!session.IsActive || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var steering = SteeringConverter.FromFramingCommand(command, session.Setup);
        var outcome = await _commands.SteerFollowAsync(
            session.CameraId,
            steering.PanVelocity,
            steering.TiltVelocity,
            steering.ZoomCounts).ConfigureAwait(false);
        if (!session.IsActive)
        {
            return;
        }

        if (outcome is CommandOutcome.Refused refused)
        {
            LogSteeringRefused(session, refused.Reason);
            if (!_commands.IsFollowing(session.CameraId))
            {
                EndSessionExternally(session);
            }
        }
        else if (outcome is CommandOutcome.Applied applied)
        {
            CameraMoveResult? failed = null;
            foreach (var result in applied.TransportResults)
            {
                if (!result.Succeeded)
                {
                    failed = result;
                    break;
                }
            }

            if (failed is { } failure)
            {
                _log.Write(
                    LogLevel.Warning,
                    "follow.steering.failed",
                    $"{session.Camera.Name} Follow steering was not confirmed: {failure.Outcome} — {failure.Detail}",
                    CommonFields(
                        session,
                        StateName(session.State),
                        $"{failure.Outcome}: {failure.Detail}",
                        "TransportFailed"));
            }
        }
    }

    private async Task HandleTickExceptionAsync(Session session, Exception exception)
    {
        if (!session.IsActive)
        {
            return;
        }

        _log.Write(
            LogLevel.Error,
            "follow.tick.failed",
            $"{session.Camera.Name} Follow tick failed: {exception.Message}",
            CommonFields(session, StateName(session.State), exception.Message, "Fault"));
        await EndForPerceptionFaultAsync(session, $"perception loop failed: {exception.Message}")
            .ConfigureAwait(false);
    }

    private void UpdateShotSize(Session session)
    {
        var guardSize = _commands.FollowShotSize(session.CameraId);
        var guardShotId = _commands.FollowShot(session.CameraId);
        if (guardSize == session.LastGuardSize &&
            string.Equals(guardShotId, session.LastGuardShotId, StringComparison.Ordinal))
        {
            return;
        }

        ShotConfig? shot = guardShotId is not null && _shots.TryGetValue(guardShotId, out var found)
            ? found
            : null;
        session.LastGuardShotId = guardShotId;
        session.LastGuardSize = guardSize;

        if (guardSize is { } size && shot?.Size is { } declaredSize)
        {
            session.ShotSize = declaredSize;
            session.Rule = _baseRule.ForShotSize(declaredSize);
            session.Controller.Retune(session.Rule);
            session.FramingPoint = FramingPoint.FromRule(session.Rule);
            PublishActiveState(session);

            var key = ShotSizeWords.Key(declaredSize);
            var reason = shot is null
                ? $"the nearest saved Shot declares the {key} size"
                : $"the nearest saved Shot “{shot.Name}” declares the {key} size";
            var fields = CommonFields(session, StateName(session.State), reason, "Retargeted");
            fields["shot-size"] = key;
            _log.Write(
                LogLevel.Information,
                "follow.shot-size",
                $"{session.Camera.Name} Follow retargeted to the {key} shot size.",
                fields);
            return;
        }

        // The guard kept its previous shot size because the nearest saved Shot declared no size,
        // or there was no saved Shot near the new zoom.
        PublishActiveState(session);
        var unchangedReason = shot is null
            ? "no saved Shot is near the new zoom, so the shot size is unchanged"
            : $"the nearest saved Shot “{shot.Name}” has no declared size, so the shot size is unchanged";
        var unchangedFields = CommonFields(
            session,
            StateName(session.State),
            unchangedReason,
            "Unchanged");
        unchangedFields["shot-size"] = ShotSizeWords.Key(session.ShotSize);
        _log.Write(
            LogLevel.Information,
            "follow.shot-size",
            $"{session.Camera.Name} Follow kept the {ShotSizeWords.Key(session.ShotSize)} shot size: " +
            $"{unchangedReason}.",
            unchangedFields);
    }

    private void MarkLost(Session session, string reason)
    {
        var wasLost = session.State == FollowState.Lost;
        session.State = FollowState.Lost;
        session.Reason = reason;
        session.StopCause = null;
        PublishActiveState(session);
        if (wasLost)
        {
            return;
        }

        _log.Write(
            LogLevel.Information,
            "follow.lost",
            $"{session.Camera.Name} Follow is Lost: {reason}. Holding the shot with an explicit stop.",
            CommonFields(session, nameof(FollowState.Lost), reason, "Holding"));
    }

    private void MarkReacquired(Session session)
    {
        session.State = FollowState.Following;
        session.Reason = null;
        session.StopCause = null;
        PublishActiveState(session);
        _log.Write(
            LogLevel.Information,
            "follow.reacquired",
            $"{session.Camera.Name} Follow re-acquired the bound person and resumed without a jump.",
            CommonFields(
                session,
                nameof(FollowState.Following),
                "the bound identity is visible again",
                "Resumed"));
    }

    private void EndSessionExternally(Session session)
    {
        if (!TryEndSession(session))
        {
            return;
        }

        DisposeSessionResources(session);
        lock (_gate)
        {
            _sessions.Remove(session.CameraId);
        }

        var ended = _commands.LastFollowEnd(session.CameraId);
        var cause = ended?.Cause ?? SafetyStopCause.VolunteerStop;
        var reason = ended?.Reason ?? "Follow ended outside the runtime";
        MarkStopped(session, cause, reason);
        LogStopped(session, cause, reason, null);
    }

    private async Task EndForPerceptionFaultAsync(Session session, string reason)
    {
        if (!TryEndSession(session))
        {
            return;
        }

        DisposeSessionResources(session);
        lock (_gate)
        {
            _sessions.Remove(session.CameraId);
        }

        var fullReason = $"perception fault: {reason}";
        session.State = FollowState.Stopped;
        session.StopCause = SafetyStopCause.PerceptionFault;
        session.Reason = fullReason;
        StoreState(session, FollowState.Stopped, fullReason, SafetyStopCause.PerceptionFault);

        string? delivery = null;
        try
        {
            var outcome = await _commands.StopFollowForCauseAsync(
                session.CameraId,
                SafetyStopCause.PerceptionFault,
                fullReason).ConfigureAwait(false);
            delivery = outcome.Delivery?.ToString();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Error(
                "follow.stop.failed",
                $"{session.Camera.Name} Follow could not be stopped after a perception fault: {exception.Message}",
                ("camera", session.CameraId),
                ("state", nameof(FollowState.Stopped)),
                ("reason", exception.Message),
                ("outcome", "Undelivered"));
        }

        LogStopped(session, SafetyStopCause.PerceptionFault, fullReason, delivery);
    }

    private void MarkStopped(Session session, SafetyStopCause cause, string reason)
    {
        session.State = FollowState.Stopped;
        session.StopCause = cause;
        session.Reason = reason;
        StoreState(session, FollowState.Stopped, reason, cause);
    }

    private bool TryEndSession(Session session) =>
        Interlocked.Exchange(ref session.Ended, 1) == 0;

    private void DisposeSessionResources(Session session)
    {
        session.Timer?.Dispose();
        session.Timer = null;
        try
        {
            _perception.StopFollowing(session.CameraId);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _log.Warning(
                "follow.perception.stop-failed",
                $"{session.Camera.Name} perception could not be stopped: {exception.Message}",
                ("camera", session.CameraId),
                ("state", StateName(session.State)),
                ("reason", exception.Message),
                ("outcome", "Failed"));
        }
    }

    private void OnSwitcherChanged(object? sender, SwitcherSnapshot snapshot) => SyncSessionsWithGuard();

    private void OnCameraStateChanged(object? sender, CameraStateChangedEventArgs change) => SyncSessionsWithGuard();

    private void SyncSessionsWithGuard()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        List<Session> sessions;
        lock (_gate)
        {
            sessions = _sessions.Values.ToList();
        }

        foreach (var session in sessions)
        {
            if (session.IsActive && !_commands.IsFollowing(session.CameraId))
            {
                EndSessionExternally(session);
            }
        }
    }

    private void PublishActiveState(Session session)
    {
        if (!session.IsActive)
        {
            return;
        }

        var state = BuildState(session, session.State, session.Reason, session.StopCause);
        lock (_gate)
        {
            if (_sessions.TryGetValue(session.CameraId, out var current) &&
                ReferenceEquals(current, session))
            {
                _states[session.CameraId] = state;
            }
        }
    }

    private void StoreState(
        Session session,
        FollowState state,
        string? reason,
        SafetyStopCause? stopCause)
    {
        var snapshot = BuildState(session, state, reason, stopCause);
        lock (_gate)
        {
            _states[session.CameraId] = snapshot;
        }
    }

    private static FollowCameraState BuildState(
        Session session,
        FollowState state,
        string? reason,
        SafetyStopCause? stopCause) =>
        new(
            session.CameraId,
            state,
            session.ShotSize,
            session.Setup.IsEstimated,
            session.Setup.EstimatedFields,
            reason,
            stopCause,
            session.Controller.Pose,
            session.Controller.PredictionHorizon,
            session.Controller.PredictionHorizonBasis,
            session.Rule,
            FramingRule.DefaultSource);

    private void LogStarted(Session session)
    {
        var fields = CommonFields(
            session,
            nameof(FollowState.Following),
            "Follow was started on the Camera on Next or Live",
            "Started");
        fields["shot-size"] = ShotSizeWords.Key(session.ShotSize);
        _log.Write(
            LogLevel.Information,
            "follow.started",
            $"{session.Camera.Name} Follow started at the {ShotSizeWords.Key(session.ShotSize)} shot size" +
            (session.Setup.IsEstimated ? " using estimated geometry." : "."),
            fields);

        var ruleFields = CommonFields(
            session,
            nameof(FollowState.Following),
            FramingRule.DefaultSource,
            "InUse");
        ruleFields["eye-line"] = session.Rule.EyeLineFraction;
        ruleFields["shot-scale"] = session.Rule.ShotScale;
        ruleFields["lead-room"] = session.Rule.LeadRoomFraction;
        ruleFields["dead-zone-width"] = session.Rule.DeadZoneWidthFraction;
        ruleFields["dead-zone-height"] = session.Rule.DeadZoneHeightFraction;
        ruleFields["easing-per-second"] = session.Rule.EasingRatePerSecond;
        ruleFields["acceleration-deg-per-second-squared"] =
            _controllerOptions.AccelerationDegreesPerSecondSquared;
        ruleFields["stop-threshold-deg-per-second"] =
            _controllerOptions.StopThresholdDegreesPerSecond;
        ruleFields["rule-source"] = FramingRule.DefaultSource;
        ruleFields["shot-size"] = ShotSizeWords.Key(session.ShotSize);
        _log.Write(
            LogLevel.Information,
            "follow.rule.in-use",
            $"{session.Camera.Name} Follow framing rule in use: {FramingRule.DefaultSource}.",
            ruleFields);

        if (session.Setup.IsEstimated || session.Setup.EstimatedFields.Count > 0)
        {
            var geometryReason =
                "one or more drive fields come from a declared estimate (ADR 0005)";
            var geometryFields = CommonFields(
                session,
                nameof(FollowState.Following),
                geometryReason,
                "Estimated");
            _log.Write(
                LogLevel.Information,
                "follow.geometry.estimated",
                $"{session.Camera.Name} Follow geometry is estimated: " +
                $"{FormatEstimatedFields(session.Setup.EstimatedFields)}.",
                geometryFields);
        }
    }

    private void LogStopped(
        Session session,
        SafetyStopCause cause,
        string reason,
        string? delivery)
    {
        var fields = CommonFields(session, nameof(FollowState.Stopped), reason, "Stopped");
        fields["cause"] = cause.ToString();
        if (delivery is not null)
        {
            fields["delivery"] = delivery;
        }

        _log.Write(
            LogLevel.Information,
            "follow.stopped",
            $"{session.Camera.Name} Follow stopped: {cause} — {reason}",
            fields);
    }

    private void LogSteeringRefused(Session session, string reason)
    {
        _log.Write(
            LogLevel.Warning,
            "follow.steering.refused",
            $"{session.Camera.Name} Follow steering was refused: {reason}",
            CommonFields(session, StateName(session.State), reason, "Refused"));
    }

    private Dictionary<string, object?> CommonFields(
        Session session,
        string state,
        string reason,
        string outcome) =>
        new(StringComparer.Ordinal)
        {
            ["camera"] = session.CameraId,
            ["state"] = state,
            ["reason"] = reason,
            ["outcome"] = outcome,
            ["estimated"] = session.Setup.IsEstimated,
            ["estimated-fields"] = FormatEstimatedFields(session.Setup.EstimatedFields),
            ["horizon-ms"] = session.Controller.PredictionHorizon.TotalMilliseconds,
            ["horizon-basis"] = session.Controller.PredictionHorizonBasis,
            ["rule-source"] = FramingRule.DefaultSource,
        };

    private static string StateName(FollowState state) => state switch
    {
        FollowState.Following => nameof(FollowState.Following),
        FollowState.Lost => nameof(FollowState.Lost),
        FollowState.Stopped => nameof(FollowState.Stopped),
        FollowState.Unavailable => nameof(FollowState.Unavailable),
        _ => nameof(FollowState.Off),
    };

    private static string FormatEstimatedFields(IReadOnlyList<EstimatedGeometryField> fields) =>
        fields.Count == 0
            ? string.Empty
            : string.Join("; ", fields.Select(field => $"{field.Field} ({field.Source})"));

    private sealed record StartCandidate(
        CameraConfig Camera,
        CameraSetup Setup,
        CameraPosition Position,
        PreviewFrameTap Tap);

    private sealed class Session
    {
        public Session(
            CameraConfig camera,
            CameraSetup setup,
            PreviewFrameTap tap,
            FramingController controller,
            PersonTracker tracker,
            FramingRule rule,
            ShotSize shotSize,
            long startTimestamp,
            string? lastGuardShotId,
            ShotSize? lastGuardSize)
        {
            Camera = camera;
            Setup = setup;
            Tap = tap;
            Controller = controller;
            Tracker = tracker;
            Rule = rule;
            ShotSize = shotSize;
            StartTimestamp = startTimestamp;
            LastGuardShotId = lastGuardShotId;
            LastGuardSize = lastGuardSize;
            FramingPoint = FramingPoint.FromRule(rule);
        }

        public CameraConfig Camera { get; }
        public string CameraId => Camera.Id;
        public CameraSetup Setup { get; }
        public PreviewFrameTap Tap { get; }
        public FramingController Controller { get; }
        public PersonTracker Tracker { get; }
        public FramingPoint FramingPoint { get; set; }
        public FramingRule Rule { get; set; }
        public ShotSize ShotSize { get; set; }
        public long StartTimestamp { get; }
        public string? LastGuardShotId { get; set; }
        public ShotSize? LastGuardSize { get; set; }
        public ITimer? Timer { get; set; }
        public SemaphoreSlim TickGate { get; } = new(1, 1);
        public int Ended;
        public FollowState State { get; set; } = FollowState.Following;
        public string? Reason { get; set; }
        public SafetyStopCause? StopCause { get; set; }
        public bool IsActive => Volatile.Read(ref Ended) == 0;
    }
}
