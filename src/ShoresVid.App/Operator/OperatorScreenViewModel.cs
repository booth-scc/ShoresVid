using System.Collections.Concurrent;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Operator;

/// <summary>
/// The production operator screen's whole behaviour, kept out of the XAML. It reads switcher
/// truth and camera link state, pulls preview frames, and sends every camera command through
/// <see cref="ICameraCommands"/> (the Actuation guard in production). It never stages or cuts:
/// Companion owns the switcher (ADR 0001), so the screen reads Next and acts on it.
/// </summary>
public sealed class OperatorScreenViewModel : ObservableObject, IDisposable
{
    public const string UnknownSwitcherText = MonitorViewModel.UnknownSourceText;
    private const int PanStep = ControlsPanelViewModel.PanStepCounts;
    private const int TiltStep = ControlsPanelViewModel.TiltStepCounts;
    private const int ZoomStep = ControlsPanelViewModel.ZoomStepCounts;

    public const string ConfirmationOpenNotice = "Finish or cancel the Live confirmation first.";

    public static readonly TimeSpan HoldRepeatInterval = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan HoldRenewInterval = TimeSpan.FromMilliseconds(100);

    private static readonly TimeSpan ConnectingGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PreviewStaleAfter = TimeSpan.FromSeconds(2);

    private readonly string? _appVersion;
    private readonly string _configPath;
    private readonly IReadOnlyList<ConfigError> _configErrors;
    private readonly IShotWriter? _shotWriter;
    private readonly SwitcherInputMap? _inputMap;
    private readonly IReadOnlyDictionary<string, CameraConfig> _camerasById;
    private ShoresVidConfig? _config;
    private readonly ISwitcherState _switcher;
    private readonly ICameraCommands? _commands;
    private readonly IReadOnlyDictionary<string, IPreviewSource> _previews;
    private readonly string? _previewsUnavailable;
    private readonly TimeProvider _clock;
    private readonly bool _configValid;
    private readonly ISafetyStops? _safetyStops;
    private readonly IAppLog? _log;
    private readonly IFollowRuntime? _follow;
    private readonly ConcurrentQueue<SafetyStopOutcome> _safetyNotices = new();

    private readonly Dictionary<string, PreviewFrame?> _heldFrames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastFrameAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _connectingSince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PreviewReading> _readings = new(StringComparer.Ordinal);
    private readonly Queue<(PreviewFrame Frame, int RetireAt)> _retiredFrames = new();

    private int _generation;
    private bool _disposed;
    private bool _hasBanner;
    private FailureBanner? _banner;
    private ConfirmationViewModel? _pendingConfirmation;
    private string _noticeText = "";
    private string? _nextCameraId;

    // Written on the UI thread and cleared from the supervisor's thread when it stops the move.
    // _holdGate serializes that stop against starting a repeat nudge or a ReleaseAsync call, and
    // _stoppedHoldGeneration is the flag that makes the stop win: once it equals a hold's
    // generation, that hold sends nothing more and is never released as if the volunteer let go.
    private readonly Lock _holdGate = new();
    private volatile HoldState? _hold;
    private int _holdSequence;
    private int _stoppedHoldGeneration;
    private DateTimeOffset _lastHoldNudgeAt;
    private DateTimeOffset _lastHoldRenewAt;

    public OperatorScreenViewModel(
        string configPath,
        ShoresVidConfig? config,
        IReadOnlyList<ConfigError> configErrors,
        ISwitcherState switcher,
        ICameraCommands? commands,
        IReadOnlyDictionary<string, IPreviewSource>? previews = null,
        string? previewsUnavailable = null,
        TimeProvider? clock = null,
        string? appVersion = null,
        ISafetyStops? safetyStops = null,
        IShotWriter? shotWriter = null,
        IAppLog? log = null,
        IFollowRuntime? follow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentNullException.ThrowIfNull(configErrors);
        ArgumentNullException.ThrowIfNull(switcher);

        _configPath = configPath;
        _appVersion = appVersion;
        _config = config;
        _configErrors = configErrors;
        // Resolved once, at load: the input-to-camera link is a snapshot, and the live snapshot is
        // looked up by id so a later config edit cannot silently re-point a camera.
        _inputMap = config is null ? null : SwitcherInputMap.FromCameras(config.Cameras);
        _camerasById = config is null
            ? new Dictionary<string, CameraConfig>(StringComparer.Ordinal)
            : config.Cameras.ToDictionary(camera => camera.Id, StringComparer.Ordinal);
        _switcher = switcher;
        _commands = commands;
        _previews = previews ?? new Dictionary<string, IPreviewSource>(StringComparer.Ordinal);
        _previewsUnavailable = previewsUnavailable;
        _clock = clock ?? TimeProvider.System;
        _configValid = config is not null && configErrors.Count == 0;
        _safetyStops = safetyStops;
        _shotWriter = shotWriter;
        _log = log;
        _follow = follow;

        if (safetyStops is not null)
        {
            safetyStops.Stopped += OnSafetyStopped;
        }

        if (config is not null)
        {
            Sources = config.Cameras.Select(camera => new SourceTileViewModel(camera)).ToArray();
        }
        else
        {
            Sources = [];
        }

        Live = new MonitorViewModel(
            "LIVE",
            "LIVE — the congregation and the stream see this");
        Next = new MonitorViewModel(
            "NEXT",
            "NOT LIVE — the congregation sees this only after a cut on the Stream Deck");

        Controls = new ControlsPanelViewModel();
        Follow = new FollowPanelViewModel(config?.Cameras);

        Refresh();
    }

    public string ConfigPath => _configPath;

    public string ConfigPathText => $"config: {_configPath}";

    public string ScreenTitle => string.IsNullOrWhiteSpace(_appVersion)
        ? "ShoresVid · operator screen"
        : $"ShoresVid {_appVersion} · operator screen";

    public IReadOnlyList<SourceTileViewModel> Sources { get; }

    public MonitorViewModel Live { get; }

    public MonitorViewModel Next { get; }

    public ControlsPanelViewModel Controls { get; }

    public FollowPanelViewModel Follow { get; }

    /// <summary>The Follow runtime port the screen drives; exposed internally to application tests.</summary>
    internal IFollowRuntime? FollowPort => _follow;

    public FailureBanner? Banner
    {
        get => _banner;
        private set
        {
            _banner = value;
            HasBanner = value is not null;
            Notify(nameof(Banner));
        }
    }

    public bool HasBanner
    {
        get => _hasBanner;
        private set => Set(ref _hasBanner, value);
    }

    public ConfirmationViewModel? PendingConfirmation
    {
        get => _pendingConfirmation;
        private set
        {
            if (Set(ref _pendingConfirmation, value))
            {
                Notify(nameof(HasPendingConfirmation));
            }
        }
    }

    public bool HasPendingConfirmation => _pendingConfirmation is not null;

    /// <summary>The guard's own sentence for the last command, or the cancel/expiry promise.</summary>
    public string NoticeText
    {
        get => _noticeText;
        private set
        {
            if (Set(ref _noticeText, value))
            {
                Notify(nameof(HasNotice));
            }
        }
    }

    public bool HasNotice => _noticeText.Length > 0;

    /// <summary>
    /// Re-reads everything that can change without a click: switcher truth, camera links,
    /// preview frames and the pending confirmation's expiry. The window calls this on a timer, so
    /// recovery is visible without a manual refresh.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _generation++;
        RetireFrames();

        var snapshot = _switcher.Current;
        var statuses = ReadStatuses();
        ReadPreviews();

        var usable = snapshot.IsUsable;
        var liveCamera = usable ? FindCamera(snapshot.Live) : null;
        var nextCamera = usable ? FindCamera(snapshot.Next) : null;

        ApplyMonitors(snapshot, liveCamera, nextCamera);
        ApplyTiles(snapshot, statuses, usable, nextCamera);
        ApplyControls(snapshot, statuses, usable, nextCamera);
        ApplyFollow(snapshot, usable, nextCamera);

        ExpireConfirmationIfNeeded();
        DrainSafetyNotices();
        Banner = BuildBanner(snapshot, statuses);
        _nextCameraId = nextCamera?.Id;
    }

    public Task NudgeAsync(int panCounts, int tiltCounts) =>
        SendAsync((commands, cameraId) => commands.NudgeAsync(cameraId, panCounts, tiltCounts));

    public Task ZoomAsync(int zoomCounts) =>
        SendAsync((commands, cameraId) => commands.ZoomAsync(cameraId, zoomCounts));

    public Task RecallAsync(string shotId) =>
        SendAsync((commands, cameraId) => commands.RecallAsync(cameraId, shotId));

    /// <summary>
    /// Starts Follow on the Camera on Next through the Follow runtime. On Next alone it starts with
    /// no confirmation; when that Camera is also Live (Next == Live or a transition) the runtime
    /// returns the Actuation guard's confirmation, which the screen shows verbatim. A refusal
    /// starts nothing and its plain reason is shown on the panel, the tile and the notice.
    /// </summary>
    public async Task StartFollowAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_pendingConfirmation is not null)
        {
            NoticeText = ConfirmationOpenNotice;
            Refresh();
            return;
        }

        var snapshot = _switcher.Current;

        if (!_configValid || _config is null)
        {
            NoticeText = "The config file is invalid, so Follow cannot start.";
            Refresh();
            return;
        }

        if (_follow is null)
        {
            NoticeText = "Follow is not available in this build.";
            Refresh();
            return;
        }

        if (!snapshot.IsUsable)
        {
            NoticeText = FollowMessage(snapshot, usable: false, nextCamera: null);
            Refresh();
            return;
        }

        var nextCamera = FindCamera(snapshot.Next);
        if (nextCamera is null)
        {
            NoticeText = FollowMessage(snapshot, usable: true, nextCamera: null);
            Refresh();
            return;
        }

        if (nextCamera.Kind == CameraKind.Fixed)
        {
            NoticeText = $"{nextCamera.Name} is a fixed source, so Follow is not available. Nothing was sent.";
            Refresh();
            return;
        }

        CommandOutcome outcome;
        try
        {
            outcome = await _follow.StartAsync(nextCamera.Id).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            NoticeText = $"Follow could not start: {exception.Message}";
            Refresh();
            return;
        }

        Accept(outcome);
        Refresh();
    }

    /// <summary>
    /// Stops Follow on any following Camera, including one on Live that is not on Next. It needs no
    /// confirmation and is not blocked by an open confirmation for another command; a running
    /// Follow always has to be stoppable immediately.
    /// </summary>
    public async Task StopFollowAsync(string cameraId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(cameraId))
        {
            return;
        }

        if (_follow is null)
        {
            NoticeText = "Follow is not available in this build.";
            Refresh();
            return;
        }

        CommandOutcome outcome;
        try
        {
            outcome = await _follow.StopAsync(cameraId).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            NoticeText = $"Follow could not be stopped: {exception.Message}";
            Refresh();
            return;
        }

        NoticeText = outcome is CommandOutcome.Refused refused ? refused.Reason : outcome.Message;
        Refresh();
    }

    public Task TiltPositiveAsync() => NudgeAsync(0, TiltStep);

    public Task TiltNegativeAsync() => NudgeAsync(0, -TiltStep);

    public Task PanNegativeAsync() => NudgeAsync(-PanStep, 0);

    public Task PanPositiveAsync() => NudgeAsync(PanStep, 0);

    public Task ZoomPositiveAsync() => ZoomAsync(ZoomStep);

    public Task ZoomNegativeAsync() => ZoomAsync(-ZoomStep);

    // A press begins a hold: one absolute nudge now, another every HoldRepeatInterval while the
    // pointer is down, and a lease renewal every HoldRenewInterval. The nudge is absolute and
    // repeated, not a velocity command, so every repeat re-reads the reported position through the
    // guard. A pointer-up, a lost capture, a disabled panel, or any safety stop ends it.

    public Task BeginTiltPositiveHoldAsync() => BeginHoldAsync(0, TiltStep, 0);

    public Task BeginTiltNegativeHoldAsync() => BeginHoldAsync(0, -TiltStep, 0);

    public Task BeginPanNegativeHoldAsync() => BeginHoldAsync(-PanStep, 0, 0);

    public Task BeginPanPositiveHoldAsync() => BeginHoldAsync(PanStep, 0, 0);

    public Task BeginZoomPositiveHoldAsync() => BeginHoldAsync(0, 0, ZoomStep);

    public Task BeginZoomNegativeHoldAsync() => BeginHoldAsync(0, 0, -ZoomStep);

    /// <summary>
    /// Pointer-up or capture lost: release the lease, which stops the held move. If a safety stop
    /// has already taken this hold, the supervisor's stop is the one that matters: do not send a
    /// second, "Released" stop over it.
    /// </summary>
    public async Task EndHoldAsync()
    {
        Task<SafetyStopOutcome>? release = null;

        lock (_holdGate)
        {
            var hold = _hold;
            if (hold is null)
            {
                return;
            }

            _hold = null;
            if (_stoppedHoldGeneration != hold.Generation && _safetyStops is not null)
            {
                release = _safetyStops.ReleaseAsync(hold.CameraId);
            }
        }

        if (release is not null)
        {
            await release.ConfigureAwait(true);
        }

        Refresh();
    }

    /// <summary>
    /// Called on the window's 50 ms timer. It renews the lease, repeats the absolute nudge on the
    /// hold interval, and ends the hold if the screen can no longer act on that Camera.
    /// </summary>
    public async Task PumpHoldAsync()
    {
        var hold = _hold;
        if (hold is null || _disposed)
        {
            return;
        }

        if (IsHoldStopped(hold))
        {
            ClearHold(hold);
            return;
        }

        if (_commands is null || !Controls.IsEnabled || _nextCameraId != hold.CameraId)
        {
            await EndHoldAsync().ConfigureAwait(true);
            return;
        }

        var now = _clock.GetUtcNow();

        if (now - _lastHoldRenewAt >= HoldRenewInterval)
        {
            _lastHoldRenewAt = now;
            if (_safetyStops is not null && !_safetyStops.Renew(hold.CameraId))
            {
                // The supervisor already ended this motion (for example LeaseLost); nothing is
                // left to renew and a repeat now would start motion the lease no longer covers.
                ClearHold(hold);
                return;
            }
        }

        if (now - _lastHoldNudgeAt < HoldRepeatInterval || IsHoldStopped(hold))
        {
            return;
        }

        _lastHoldNudgeAt = now;
        await SendHoldAsync(hold).ConfigureAwait(true);
    }

    private async Task BeginHoldAsync(int panCounts, int tiltCounts, int zoomCounts)
    {
        if (_disposed)
        {
            return;
        }

        if (_pendingConfirmation is not null)
        {
            NoticeText = ConfirmationOpenNotice;
            Refresh();
            return;
        }

        if (_commands is null || _nextCameraId is not { } cameraId || !Controls.IsEnabled)
        {
            NoticeText = Controls.DisabledReason.Length > 0
                ? Controls.DisabledReason
                : "That control is not available.";
            Refresh();
            return;
        }

        if (_hold is not null)
        {
            await EndHoldAsync().ConfigureAwait(true);
        }

        _safetyStops?.BeginHold(cameraId);
        HoldState hold;
        lock (_holdGate)
        {
            hold = new HoldState(cameraId, panCounts, tiltCounts, zoomCounts, ++_holdSequence);
            _hold = hold;
        }

        var now = _clock.GetUtcNow();
        _lastHoldNudgeAt = now;
        _lastHoldRenewAt = now;

        await SendHoldAsync(hold).ConfigureAwait(true);
    }

    private async Task SendHoldAsync(HoldState hold)
    {
        if (_commands is null)
        {
            return;
        }

        Task<CommandOutcome> pending;
        lock (_holdGate)
        {
            // The supervisor's stop and this check share the lock, so no nudge is started after
            // the stop was recorded. A nudge already in flight is the one the supervisor stopped.
            if (_hold != hold || _stoppedHoldGeneration == hold.Generation)
            {
                return;
            }

            pending = hold.IsZoom
                ? _commands.ZoomAsync(hold.CameraId, hold.ZoomCounts)
                : _commands.NudgeAsync(hold.CameraId, hold.PanCounts, hold.TiltCounts);
        }

        CommandOutcome outcome;
        try
        {
            outcome = await pending.ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            AbandonHold();
            NoticeText = $"The command failed: {exception.Message}";
            Refresh();
            return;
        }

        if (IsHoldStopped(hold))
        {
            // The supervisor stopped this motion while the command was in flight. Its own notice
            // is the truthful one; do not overwrite it with an applied/refused line.
            Refresh();
            return;
        }

        switch (outcome)
        {
            case CommandOutcome.Applied:
                Accept(outcome);
                Refresh();
                break;

            case CommandOutcome.NeedsConfirmation:
                // One dialog for one press. Abandon (not release) because nothing moved, so no
                // stop is sent and no lease is left to lapse into a second notice.
                AbandonHold();
                Accept(outcome);
                Refresh();
                break;

            default:
                AbandonHold();
                Accept(outcome);
                Refresh();
                break;
        }
    }

    private void AbandonHold()
    {
        HoldState? hold;
        lock (_holdGate)
        {
            hold = _hold;
            _hold = null;
        }

        if (hold is not null)
        {
            _safetyStops?.AbandonHold(hold.CameraId);
        }
    }

    private bool IsHoldStopped(HoldState hold)
    {
        lock (_holdGate)
        {
            return _stoppedHoldGeneration == hold.Generation;
        }
    }

    private void ClearHold(HoldState hold)
    {
        lock (_holdGate)
        {
            if (ReferenceEquals(_hold, hold))
            {
                _hold = null;
            }
        }
    }

    /// <summary>Accepts the waiting confirmation and applies exactly the command it named.</summary>
    public async Task ConfirmAsync()
    {
        if (_pendingConfirmation is not { } pending)
        {
            return;
        }

        PendingConfirmation = null;
        CommandOutcome outcome;
        try
        {
            if (pending.Command is StartFollowCommand && _follow is not null)
            {
                // Follow confirms through the runtime so the session starts; it never arms a hold
                // or a manual control on the Live Camera.
                outcome = await _follow
                    .ConfirmStartAsync(pending.Token, pending.CameraId, pending.Command)
                    .ConfigureAwait(true);
            }
            else if (_commands is not null)
            {
                outcome = await _commands
                    .ConfirmAsync(pending.Token, pending.CameraId, pending.Command)
                    .ConfigureAwait(true);
            }
            else
            {
                return;
            }
        }
        catch (Exception exception)
        {
            NoticeText = $"The command failed: {exception.Message}";
            Refresh();
            return;
        }

        Accept(outcome);
        Refresh();
    }

    /// <summary>
    /// Declines the waiting confirmation. The guard's Cancel is a no-op, so this promises exactly
    /// what happened: nothing moved.
    /// </summary>
    public void Cancel()
    {
        if (_pendingConfirmation is not { } pending)
        {
            return;
        }

        if (pending.Command is StartFollowCommand && _follow is not null)
        {
            _follow.CancelStart(pending.Token);
        }
        else
        {
            _commands?.Cancel(pending.Token);
        }

        PendingConfirmation = null;
        NoticeText = "Cancelled — nothing moved.";
        Refresh();
    }

    /// <summary>
    /// Saves the Camera on Next's current reported position as a named Shot. It writes the config
    /// through <see cref="IShotWriter"/> and updates the grid in place; it sends no camera command.
    /// </summary>
    public async Task SaveShotAsync()
    {
        if (_disposed)
        {
            return;
        }

        await Task.Yield();

        if (_pendingConfirmation is not null)
        {
            NoticeText = ConfirmationOpenNotice;
            Refresh();
            return;
        }

        if (_shotWriter is null || _config is null || _commands is null)
        {
            NoticeText = _config is null
                ? "The config file is invalid, so nothing can be saved."
                : "Saving shots is not available in this build.";
            Refresh();
            return;
        }

        if (_nextCameraId is not { } cameraId || !Controls.IsEnabled)
        {
            NoticeText = Controls.DisabledReason.Length > 0
                ? Controls.DisabledReason
                : "No camera is ready to save a shot from.";
            Refresh();
            return;
        }

        var cameraName = _config.Cameras
            .FirstOrDefault(camera => string.Equals(camera.Id, cameraId, StringComparison.Ordinal))
            ?.Name ?? cameraId;
        var status = _commands.Status(cameraId);
        if (status.State != CameraConnectionState.Online || status.LastPosition is not { } position)
        {
            NoticeText =
                $"{cameraName} has not reported a current position, so there is nothing to save yet.";
            Refresh();
            return;
        }

        ShotSaveResult result;
        try
        {
            result = _shotWriter.Save(
                _configPath,
                cameraId,
                Controls.NewShotName,
                position,
                Controls.NewShotSize);
        }
        catch (Exception exception)
        {
            NoticeText = $"The shot was not saved: {exception.Message}";
            Refresh();
            return;
        }

        if (!result.Saved)
        {
            NoticeText = result.Message;
            Refresh();
            return;
        }

        _config = _config with { Shots = result.Shots };
        _commands.ReloadShots(result.Shots);
        Controls.NewShotName = "";
        Controls.NewShotSize = null;
        NoticeText = result.Message;
        Refresh();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hold = null;

        if (_safetyStops is not null)
        {
            _safetyStops.Stopped -= OnSafetyStopped;
        }

        foreach (var frame in _heldFrames.Values)
        {
            frame?.Dispose();
        }

        _heldFrames.Clear();

        while (_retiredFrames.Count > 0)
        {
            _retiredFrames.Dequeue().Frame.Dispose();
        }

        foreach (var preview in _previews.Values.Distinct())
        {
            preview.Dispose();
        }
    }

    private async Task SendAsync(
        Func<ICameraCommands, string, Task<CommandOutcome>> send)
    {
        if (_pendingConfirmation is not null)
        {
            NoticeText = ConfirmationOpenNotice;
            Refresh();
            return;
        }

        if (_commands is null || _nextCameraId is not { } cameraId || !Controls.IsEnabled)
        {
            NoticeText = Controls.DisabledReason.Length > 0
                ? Controls.DisabledReason
                : "That control is not available.";
            Refresh();
            return;
        }

        CommandOutcome outcome;
        try
        {
            outcome = await send(_commands, cameraId).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            NoticeText = $"The command failed: {exception.Message}";
            Refresh();
            return;
        }

        Accept(outcome);
        Refresh();
    }

    private void Accept(CommandOutcome outcome)
    {
        switch (outcome)
        {
            case CommandOutcome.NeedsConfirmation needs:
                PendingConfirmation = ConfirmationViewModel.From(needs.Request);
                NoticeText = "";
                break;

            case CommandOutcome.Refused refused:
                PendingConfirmation = null;
                NoticeText = refused.Reason;
                break;

            default:
                PendingConfirmation = null;
                NoticeText = outcome.Message;
                break;
        }
    }

    private void ExpireConfirmationIfNeeded()
    {
        if (_pendingConfirmation is not { } pending || !pending.HasExpired(_clock.GetUtcNow()))
        {
            return;
        }

        // The token has expired in the guard too, so Cancel is already a no-op; calling it anyway
        // keeps the one rule that closing the dialog never leaves a live token behind.
        _commands?.Cancel(pending.Token);
        PendingConfirmation = null;
        NoticeText = "The confirmation expired — nothing moved. Ask for the move again.";
    }

    private void OnSafetyStopped(object? sender, SafetyStopOutcome outcome)
    {
        HoldState? stopped = null;

        lock (_holdGate)
        {
            var hold = _hold;
            if (hold is not null &&
                string.Equals(hold.CameraId, outcome.CameraId, StringComparison.Ordinal))
            {
                // Mark the generation before clearing the reference: the pump and EndHold both
                // read this flag under the same lock, so neither sends another nudge nor labels
                // the supervisor's stop as a volunteer "Released".
                _stoppedHoldGeneration = hold.Generation;
                _hold = null;
                stopped = hold;
            }
        }

        if (stopped is not null)
        {
            var name = _config?.Cameras
                .FirstOrDefault(camera => string.Equals(camera.Id, stopped.CameraId, StringComparison.Ordinal))
                ?.Name ?? stopped.CameraId;

            _log?.Information(
                "actuation.hold.stopped",
                $"{name}'s held move ended with the supervisor's cause: {outcome.Cause}.",
                ("camera", stopped.CameraId),
                ("cause", outcome.Cause.ToString()),
                ("outcome", outcome.Delivery.ToString()));
        }

        _safetyNotices.Enqueue(outcome);
    }

    /// <summary>
    /// Reports the supervisor's cause, not a cause inferred from the last button. A skipped stop
    /// changed nothing, so it is not shown as an event; it is already in the safety log.
    /// </summary>
    private void DrainSafetyNotices()
    {
        SafetyStopOutcome? last = null;
        while (_safetyNotices.TryDequeue(out var outcome))
        {
            if (outcome.Delivery != SafetyStopDelivery.Skipped)
            {
                last = outcome;
            }
        }

        if (last is not null)
        {
            NoticeText = DescribeSafetyStop(last);
        }
    }

    private string DescribeSafetyStop(SafetyStopOutcome outcome)
    {
        var name = _config?.Cameras
            .FirstOrDefault(camera => string.Equals(camera.Id, outcome.CameraId, StringComparison.Ordinal))
            ?.Name ?? outcome.CameraId;

        var cause = outcome.Cause switch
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

        var delivery = outcome.Delivery switch
        {
            SafetyStopDelivery.Delivered => "The camera acknowledged the stop.",
            SafetyStopDelivery.Undelivered => $"The stop was not confirmed: {outcome.Detail}",
            _ => "There was no move in flight.",
        };

        return $"{name} stopped: {cause}. {delivery}";
    }

    private Dictionary<string, CameraStatus> ReadStatuses()
    {
        var statuses = new Dictionary<string, CameraStatus>(StringComparer.Ordinal);
        if (_config is null || _commands is null)
        {
            return statuses;
        }

        foreach (var camera in _config.Cameras)
        {
            statuses[camera.Id] = _commands.Status(camera.Id);
        }

        return statuses;
    }

    private void ReadPreviews()
    {
        _readings.Clear();
        if (_config is null)
        {
            return;
        }

        var now = _clock.GetUtcNow();

        foreach (var camera in _config.Cameras)
        {
            _previews.TryGetValue(camera.Id, out var source);
            PreviewFrame? fresh = null;

            if (source is not null)
            {
                try
                {
                    fresh = source.TryReceive(TimeSpan.Zero);
                }
                catch (ObjectDisposedException)
                {
                    fresh = null;
                }
            }

            if (fresh is not null)
            {
                if (PreviewBitmap.Supports(fresh))
                {
                    ReplaceFrame(camera.Id, fresh);
                    _lastFrameAt[camera.Id] = now;
                }
                else
                {
                    var format = NdiVideoFormat.Tag(fresh.FourCC);
                    fresh.Dispose();
                    _readings[camera.Id] = new PreviewReading(
                        null,
                        IsFailure: true,
                        Placeholder: $"No picture — the frame was {format}, which this screen cannot draw",
                        Detail: "The tile hides an unrenderable frame rather than showing a black rectangle.",
                        StatusText: "unrenderable picture format");
                    continue;
                }
            }

            _readings[camera.Id] = DescribePreview(camera, source, now);
        }
    }

    private PreviewReading DescribePreview(
        CameraConfig camera,
        IPreviewSource? source,
        DateTimeOffset now)
    {
        var held = _heldFrames.GetValueOrDefault(camera.Id);
        var ndiName = camera.NdiName;

        if (_previewsUnavailable is not null)
        {
            return new PreviewReading(
                null,
                IsFailure: true,
                Placeholder: $"No picture — previews are unavailable for “{ndiName}”",
                Detail: _previewsUnavailable,
                StatusText: "previews unavailable");
        }

        if (source is null)
        {
            return new PreviewReading(
                null,
                IsFailure: true,
                Placeholder: $"No picture — no preview receiver for “{ndiName}”",
                Detail: "The screen has no preview source for this camera.",
                StatusText: "no preview receiver");
        }

        switch (source.State)
        {
            case PreviewSourceState.Unavailable:
                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No picture — waiting for NDI source “{ndiName}”",
                    Detail: source.LastError
                        ?? "The NDI runtime cannot see this source. Check NDI Tools and the camera's NDI output.",
                    StatusText: "NDI source unavailable");

            case PreviewSourceState.Faulted:
                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No picture — “{ndiName}” failed",
                    Detail: source.LastError ?? "The NDI receiver reported an error.",
                    StatusText: "preview faulted");

            case PreviewSourceState.Stopped:
                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No picture — preview not running for “{ndiName}”",
                    Detail: source.LastError ?? "The preview receiver has not been started.",
                    StatusText: "preview stopped");

            case PreviewSourceState.Connecting:
                _connectingSince.TryAdd(camera.Id, now);
                var connectingFor = now - _connectingSince[camera.Id];
                if (connectingFor < ConnectingGrace)
                {
                    return new PreviewReading(
                        held,
                        IsFailure: false,
                        Placeholder: $"Connecting to “{ndiName}”…",
                        Detail: "No frames yet. The tile will show the picture when the source answers.",
                        StatusText: "connecting");
                }

                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No frames from “{ndiName}” yet",
                    Detail: $"Connecting for {Math.Round(connectingFor.TotalSeconds)} s. " +
                            "Check that NDI Tools can see that exact source name.",
                    StatusText: "no frames");

            case PreviewSourceState.Receiving:
                _connectingSince.Remove(camera.Id);
                if (held is not null &&
                    _lastFrameAt.TryGetValue(camera.Id, out var lastFrameAt) &&
                    now - lastFrameAt <= PreviewStaleAfter)
                {
                    return new PreviewReading(
                        held,
                        IsFailure: false,
                        Placeholder: "",
                        Detail: "",
                        StatusText: "receiving");
                }

                // Never show a stale picture as if it were the stage now.
                ClearFrame(camera.Id);
                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No frames from “{ndiName}”",
                    Detail: "The receiver is connected but no picture has arrived. " +
                            "The tile names the source rather than showing black.",
                    StatusText: "no frames");

            default:
                return new PreviewReading(
                    null,
                    IsFailure: true,
                    Placeholder: $"No picture — waiting for NDI source “{ndiName}”",
                    Detail: source.LastError ?? "The preview receiver has no picture.",
                    StatusText: "no picture");
        }
    }

    private void ApplyMonitors(
        SwitcherSnapshot snapshot,
        CameraConfig? liveCamera,
        CameraConfig? nextCamera)
    {
        ApplyMonitor(
            Live,
            liveCamera,
            snapshot,
            isLiveMonitor: true,
            other: nextCamera);

        ApplyMonitor(
            Next,
            nextCamera,
            snapshot,
            isLiveMonitor: false,
            other: liveCamera);
    }

    private void ApplyMonitor(
        MonitorViewModel monitor,
        CameraConfig? camera,
        SwitcherSnapshot snapshot,
        bool isLiveMonitor,
        CameraConfig? other)
    {
        var usable = snapshot.IsUsable;
        var input = isLiveMonitor ? snapshot.Live : snapshot.Next;

        if (!usable)
        {
            monitor.Apply(
                UnknownSwitcherText,
                isUnknown: true,
                statusText: "the switcher has not reported Live and Next",
                transitionNote: "",
                showTransitionNote: false);
            monitor.Picture.Apply(
                null,
                "No picture — the switcher state is unknown",
                "The monitor does not guess which camera is Live or Next.");
            return;
        }

        var name = camera?.Name ?? $"input {input}";
        var status = camera is null
            ? $"switcher input {input} is not a configured camera"
            : $"switcher input {input} · {camera.Model}";

        var inTransition = snapshot.Phase == SwitcherPhase.InTransition;
        var transitionNote = inTransition && other is not null
            ? $"BOTH SOURCES ARE LIVE — {other.Name} is also Live until the transition finishes."
            : "";

        monitor.Apply(
            name,
            isUnknown: false,
            statusText: status,
            transitionNote: transitionNote,
            showTransitionNote: inTransition);

        if (camera is null)
        {
            monitor.Picture.Apply(
                null,
                $"No picture — switcher input {input} has no configured camera",
                "Add the camera to config if this input should be on this screen.");
            return;
        }

        var reading = _readings.GetValueOrDefault(camera.Id);
        monitor.Picture.Apply(
            reading?.Frame,
            reading?.Placeholder ?? $"No picture — waiting for NDI source “{camera.NdiName}”",
            reading?.Detail ?? "");
    }

    private void ApplyTiles(
        SwitcherSnapshot snapshot,
        IReadOnlyDictionary<string, CameraStatus> statuses,
        bool usable,
        CameraConfig? nextCamera)
    {
        foreach (var tile in Sources)
        {
            var camera = tile.Camera;
            var status = statuses.GetValueOrDefault(camera.Id);
            var reading = _readings.GetValueOrDefault(camera.Id);
            var isLive = usable && snapshot.LiveInputs.Contains(camera.SwitcherInput);
            var isNext = usable && snapshot.Next == camera.SwitcherInput;
            var isControlled = usable && nextCamera?.Id == camera.Id;

            var statusText = camera.Kind == CameraKind.Fixed
                ? "fixed source — no control link"
                : status?.State switch
                {
                    CameraConnectionState.Online => "online",
                    CameraConnectionState.Connecting => "connecting — controls wait",
                    CameraConnectionState.Offline => "offline — last known position",
                    _ => "control link not reported",
                };

            tile.Apply(
                isLive: isLive,
                isNext: isNext,
                isControlled: isControlled,
                isOffline: status?.State == CameraConnectionState.Offline,
                isConnecting: status?.State == CameraConnectionState.Connecting,
                statusText: statusText,
                positionText: PositionText(status, camera.Kind == CameraKind.Fixed),
                previewStatusText: reading?.StatusText ?? "no preview");

            tile.Picture.Apply(
                reading?.Frame,
                reading?.Placeholder ?? $"No picture — waiting for NDI source “{camera.NdiName}”",
                reading?.Detail ?? "");
        }
    }

    private void ApplyControls(
        SwitcherSnapshot snapshot,
        IReadOnlyDictionary<string, CameraStatus> statuses,
        bool usable,
        CameraConfig? nextCamera)
    {
        var status = nextCamera is null ? null : statuses.GetValueOrDefault(nextCamera.Id);
        var isFixed = nextCamera?.Kind == CameraKind.Fixed;
        var isLive = nextCamera is not null && snapshot.LiveInputs.Contains(nextCamera.SwitcherInput);

        var role = !usable || nextCamera is null
            ? ""
            : isLive
                ? snapshot.Phase == SwitcherPhase.InTransition
                    ? "LIVE — both sides of a transition"
                    : "LIVE"
                : "NEXT";

        var enabled = _configValid &&
                      _commands is not null &&
                      usable &&
                      nextCamera is not null &&
                      !isFixed &&
                      status?.State == CameraConnectionState.Online;

        var disabledReason = DisabledReason(snapshot, usable, nextCamera, status, isFixed);
        var heading = nextCamera is null
            ? usable
                ? "These controls move no camera"
                : _configValid
                    ? "Controls wait for the switcher"
                    : "Controls"
            : isFixed
                ? $"{nextCamera.Name} · {role}"
                : $"These controls move {nextCamera.Name} · {role}";

        var fixedText = isFixed && nextCamera is not null
            ? $"{nextCamera.Name} is a fixed source: no pan, tilt, zoom or shots. " +
              "It can be on Next or Live, but nothing on this screen moves it."
            : "";

        var shots = _config is null || nextCamera is null || isFixed
            ? Array.Empty<ShotViewModel>()
            : _config.Shots
                .Where(shot => string.Equals(shot.CameraId, nextCamera.Id, StringComparison.Ordinal))
                .Select(shot => new ShotViewModel(
                    shot.Id,
                    shot.Name,
                    shot.PanCounts is not null && shot.TiltCounts is not null && shot.ZoomCounts is not null))
                .ToArray();

        Controls.Apply(
            heading,
            role,
            enabled,
            disabledReason,
            isFixed,
            hasTarget: nextCamera is not null,
            fixedText,
            nextCamera is null ? "" : PositionText(status, isFixed),
            shots);
    }

    private void ApplyFollow(
        SwitcherSnapshot snapshot,
        bool usable,
        CameraConfig? nextCamera)
    {
        var states = new Dictionary<string, FollowCameraState>(StringComparer.Ordinal);
        if (_config is not null)
        {
            foreach (var camera in _config.Cameras)
            {
                states[camera.Id] = _follow?.Snapshot(camera.Id) ?? FollowCameraState.Off(camera.Id);
            }
        }

        Follow.ApplyMessage(FollowMessage(snapshot, usable, nextCamera));
        var canStartNow = _configValid &&
                          _follow is not null &&
                          usable &&
                          nextCamera is not null &&
                          nextCamera.Kind == CameraKind.Ptz;
        Follow.Apply(
            states,
            switcherUsable: usable,
            liveInputs: usable ? snapshot.LiveInputs : [],
            nextInput: usable ? snapshot.Next : null,
            canStartNow: canStartNow,
            hasRuntime: _follow is not null);

        foreach (var tile in Sources)
        {
            tile.ApplyFollow(
                states.TryGetValue(tile.Id, out var state)
                    ? state
                    : FollowCameraState.Off(tile.Id));
        }
    }

    private string FollowMessage(
        SwitcherSnapshot snapshot,
        bool usable,
        CameraConfig? nextCamera)
    {
        if (!_configValid)
        {
            return "The config file is invalid, so Follow cannot start.";
        }

        if (_follow is null)
        {
            return "Follow is not available in this build.";
        }

        if (!usable)
        {
            return snapshot.Connection == SwitcherConnection.Connecting
                ? "The switcher is connecting. Follow waits until Live and Next are known."
                : "The switcher's Live and Next are unknown. Follow waits until it reconnects.";
        }

        if (nextCamera is null)
        {
            return "No configured Camera is on Next, so Follow has no Camera to start on. " +
                   "A Follow on Live still continues.";
        }

        if (nextCamera.Kind == CameraKind.Fixed)
        {
            return $"{nextCamera.Name} is a fixed source, so Follow is not available on it.";
        }

        return "";
    }

    private string DisabledReason(
        SwitcherSnapshot snapshot,
        bool usable,
        CameraConfig? nextCamera,
        CameraStatus? status,
        bool isFixed)
    {
        if (!_configValid)
        {
            return "The config file is invalid, so nothing can be moved.";
        }

        if (_commands is null)
        {
            return "Camera control is not available in this build.";
        }

        if (!usable)
        {
            return snapshot.Connection == SwitcherConnection.Connecting
                ? "The switcher is connecting. Controls wait until Live and Next are known."
                : "The switcher's Live and Next are unknown. Controls wait until it reconnects.";
        }

        if (nextCamera is null)
        {
            return "No camera is on Next.";
        }

        if (isFixed)
        {
            return "";
        }

        return status?.State switch
        {
            CameraConnectionState.Online => "",
            CameraConnectionState.Connecting =>
                $"{nextCamera.Name} is connecting. Controls wait for its control link.",
            CameraConnectionState.Offline =>
                $"{nextCamera.Name} is offline. Its position is last known; no queued move will resume.",
            _ => $"{nextCamera.Name} has not reported a control link. Controls are disabled.",
        };
    }

    private FailureBanner? BuildBanner(
        SwitcherSnapshot snapshot,
        IReadOnlyDictionary<string, CameraStatus> statuses)
    {
        if (!_configValid)
        {
            IReadOnlyList<ConfigError> errors = _configErrors.Count > 0
                ? _configErrors
                : [new ConfigError("config.unavailable", "the config could not be loaded")];

            return new FailureBanner(
                FailureKind.ConfigError,
                "Configuration error — nothing can be moved",
                $"The app cannot run from “{_configPath}”. " +
                string.Join(" ", errors.Select(error => $"{error.Code}: {error.Message}")),
                "Fix the named field in that file, then restart ShoresVid. The Stream Deck is unaffected.");
        }

        if (!snapshot.IsUsable)
        {
            return snapshot.Connection switch
            {
                SwitcherConnection.Connecting => new FailureBanner(
                    FailureKind.SwitcherUnknown,
                    "Switcher connecting — Live and Next are unknown",
                    "ShoresVid is opening a session with the switcher. Nothing on the monitors is current.",
                    "Wait for it to answer. If it does not, use the Stream Deck."),

                SwitcherConnection.Connected => new FailureBanner(
                    FailureKind.SwitcherUnknown,
                    "Switcher state unknown — Live and Next have not arrived",
                    "The switcher answered but has not reported both Live and Next, so nothing here is current.",
                    "Wait a moment. If it persists, use the Stream Deck."),

                _ => new FailureBanner(
                    FailureKind.SwitcherUnknown,
                    "Switcher disconnected — Live and Next are unknown",
                    "The switcher is not responding, so ShoresVid will not guess what is Live.",
                    "Use the Stream Deck. ShoresVid reconnects by itself when the switcher answers."),
            };
        }

        if (snapshot.Phase == SwitcherPhase.InTransition)
        {
            var from = FindCamera(snapshot.Live)?.Name ?? $"input {snapshot.Live}";
            var to = FindCamera(snapshot.Next)?.Name ?? $"input {snapshot.Next}";
            return new FailureBanner(
                FailureKind.SwitcherTransition,
                $"Switcher changing source — {from} and {to} are both Live",
                "A transition is in progress. Both sources are Live until it finishes, " +
                "so a command on the incoming Camera asks for confirmation.",
                "Wait for the transition to finish, or confirm the move deliberately.",
                IsWarning: true);
        }

        if (PrimaryCameraNotOnline(snapshot, statuses) is { } offline)
        {
            var status = offline.Status!;
            return new FailureBanner(
                FailureKind.CameraOffline,
                status.State == CameraConnectionState.Connecting
                    ? $"{offline.Camera.Name} is connecting — its controls wait"
                    : $"{offline.Camera.Name} is offline — its controls are disabled",
                status.State == CameraConnectionState.Connecting
                    ? $"{offline.Camera.Name} has not answered yet. No queued move will resume."
                    : $"{offline.Camera.Name}'s remembered position is labelled last known. " +
                      "No queued move resumes.",
                "Check the camera's power and network. Use the Stream Deck if you need a cut.",
                IsWarning: true);
        }

        if (PrimaryPreviewMissing(snapshot) is { } missing)
        {
            if (_previewsUnavailable is not null)
            {
                return new FailureBanner(
                    FailureKind.PreviewMissing,
                    "Previews unavailable — no camera pictures",
                    _previewsUnavailable,
                    "Check NDI Tools and the cameras' NDI output. Camera controls still work.",
                    IsWarning: true);
            }

            return new FailureBanner(
                FailureKind.PreviewMissing,
                $"No picture on {missing.Camera.Name} — expected NDI source “{missing.Camera.NdiName}”",
                missing.Reading.Detail,
                $"Check that “{missing.Camera.NdiName}” is running and visible to NDI on this PC. " +
                "Camera controls still work.",
                IsWarning: true);
        }

        return null;
    }

    private (CameraConfig Camera, CameraStatus? Status)? PrimaryCameraNotOnline(
        SwitcherSnapshot snapshot,
        IReadOnlyDictionary<string, CameraStatus> statuses)
    {
        foreach (var camera in AttentionOrder(snapshot))
        {
            if (camera.Kind == CameraKind.Fixed)
            {
                continue;
            }

            var status = statuses.GetValueOrDefault(camera.Id);
            if (status?.State is CameraConnectionState.Offline or CameraConnectionState.Connecting)
            {
                return (camera, status);
            }
        }

        return null;
    }

    private (CameraConfig Camera, PreviewReading Reading)? PrimaryPreviewMissing(SwitcherSnapshot snapshot)
    {
        foreach (var camera in AttentionOrder(snapshot))
        {
            if (_readings.GetValueOrDefault(camera.Id) is { IsFailure: true } reading)
            {
                return (camera, reading);
            }
        }

        return null;
    }

    /// <summary>
    /// The camera the screen should talk about first: the one on Next (what the controls move),
    /// then the one on Live, then config order for everything else.
    /// </summary>
    private IEnumerable<CameraConfig> AttentionOrder(SwitcherSnapshot snapshot)
    {
        if (_config is null)
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (snapshot.IsUsable && FindCamera(snapshot.Next) is { } next && seen.Add(next.Id))
        {
            yield return next;
        }

        if (snapshot.IsUsable && FindCamera(snapshot.Live) is { } live && seen.Add(live.Id))
        {
            yield return live;
        }

        foreach (var camera in _config.Cameras)
        {
            if (seen.Add(camera.Id))
            {
                yield return camera;
            }
        }
    }

    private CameraConfig? FindCamera(int? switcherInput)
    {
        if (switcherInput is not { } input || _inputMap is null)
        {
            return null;
        }

        return _inputMap.TryGetCameraId(input, out var cameraId) && cameraId is not null
            ? _camerasById.GetValueOrDefault(cameraId)
            : null;
    }

    private static string PositionText(CameraStatus? status, bool isFixed)
    {
        if (isFixed)
        {
            return "fixed picture — no pan, tilt or zoom";
        }

        if (status?.LastPosition is not { } position)
        {
            return status?.State == CameraConnectionState.Online
                ? "position not reported"
                : "last known position not reported";
        }

        var prefix = status.State == CameraConnectionState.Online ? "" : "last known — ";
        return $"{prefix}pan {position.PanCounts} · tilt {position.TiltCounts} · " +
               $"zoom {position.ZoomCounts} counts";
    }

    private void ReplaceFrame(string cameraId, PreviewFrame frame)
    {
        if (_heldFrames.TryGetValue(cameraId, out var previous) && previous is not null)
        {
            Retire(previous);
        }

        _heldFrames[cameraId] = frame;
    }

    private void ClearFrame(string cameraId)
    {
        if (_heldFrames.TryGetValue(cameraId, out var previous) && previous is not null)
        {
            Retire(previous);
        }

        _heldFrames[cameraId] = null;
    }

    private void Retire(PreviewFrame frame) =>
        _retiredFrames.Enqueue((frame, _generation + 20));

    private void RetireFrames()
    {
        while (_retiredFrames.TryPeek(out var retired) && retired.RetireAt <= _generation)
        {
            _retiredFrames.Dequeue().Frame.Dispose();
        }
    }

    private sealed record PreviewReading(
        PreviewFrame? Frame,
        bool IsFailure,
        string Placeholder,
        string Detail,
        string StatusText);

    private sealed record HoldState(
        string CameraId,
        int PanCounts,
        int TiltCounts,
        int ZoomCounts,
        int Generation)
    {
        public bool IsZoom => ZoomCounts != 0;
    }
}
