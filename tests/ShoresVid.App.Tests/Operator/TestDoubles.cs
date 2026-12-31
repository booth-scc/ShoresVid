using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Tests.Operator;

/// <summary>Switcher truth the test can move between states without a socket.</summary>
internal sealed class FakeSwitcher : ISwitcherState
{
    public SwitcherSnapshot Current { get; set; } = SwitcherSnapshots.Disconnected();

    public event EventHandler<SwitcherSnapshot>? Changed;

    public void Stable(int live, int next) => Publish(SwitcherSnapshots.Stable(live, next));

    public void InTransition(int live, int next) => Publish(SwitcherSnapshots.InTransition(live, next));

    public void Connecting() => Publish(SwitcherSnapshots.Connecting());

    public void Disconnected() => Publish(SwitcherSnapshots.Disconnected());

    public void ConnectedUnknown() => Publish(SwitcherSnapshots.ConnectedUnknown());

    private void Publish(SwitcherSnapshot snapshot)
    {
        Current = snapshot;
        Changed?.Invoke(this, snapshot);
    }
}

internal static class SwitcherSnapshots
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public static SwitcherSnapshot Stable(int live, int next) => new(
        SwitcherConnection.Connected,
        SwitcherPhase.Stable,
        live,
        next,
        [live],
        LastKnown: null,
        UpdatedAt: At,
        Age: TimeSpan.Zero);

    public static SwitcherSnapshot InTransition(int live, int next) => new(
        SwitcherConnection.Connected,
        SwitcherPhase.InTransition,
        live,
        next,
        live == next ? [live] : [live, next],
        LastKnown: null,
        UpdatedAt: At,
        Age: TimeSpan.Zero);

    public static SwitcherSnapshot Connecting() => new(
        SwitcherConnection.Connecting,
        SwitcherPhase.Unknown,
        Live: null,
        Next: null,
        LiveInputs: [],
        LastKnown: null,
        UpdatedAt: null,
        Age: null);

    public static SwitcherSnapshot Disconnected() => new(
        SwitcherConnection.Disconnected,
        SwitcherPhase.Unknown,
        Live: null,
        Next: null,
        LiveInputs: [],
        LastKnown: null,
        UpdatedAt: null,
        Age: null);

    public static SwitcherSnapshot ConnectedUnknown() => new(
        SwitcherConnection.Connected,
        SwitcherPhase.Unknown,
        Live: null,
        Next: null,
        LiveInputs: [],
        LastKnown: null,
        UpdatedAt: null,
        Age: null);
}

internal sealed class FakeCameraCommands : ICameraCommands
{
    public Dictionary<string, CameraStatus> Statuses { get; } = new(StringComparer.Ordinal);

    public List<string> Calls { get; } = [];

    public List<string> ConfirmedTokens { get; } = [];

    public List<string> CancelledTokens { get; } = [];

    /// <summary>Camera ids whose commands must wait for the Live confirmation.</summary>
    public HashSet<string> LiveCameras { get; } = new(StringComparer.Ordinal);

    public Func<CameraCommand, string>? Refusal { get; set; }

    public ConfirmationRequest? Confirmation { get; set; }

    public CommandOutcome? ConfirmOutcome { get; set; }

    /// <summary>Lets a test raise a supervisor stop from inside a command, deterministically.</summary>
    public Action? DuringNudge { get; set; }

    public Task<CommandOutcome> NudgeAsync(string cameraId, int panCounts, int tiltCounts)
    {
        Calls.Add($"nudge {cameraId} {panCounts} {tiltCounts}");
        DuringNudge?.Invoke();
        return Task.FromResult(Outcome(cameraId, CameraCommand.Nudge(panCounts, tiltCounts)));
    }

    public Task<CommandOutcome> ZoomAsync(string cameraId, int zoomCounts)
    {
        Calls.Add($"zoom {cameraId} {zoomCounts}");
        return Task.FromResult(Outcome(cameraId, CameraCommand.Zoom(zoomCounts)));
    }

    public Task<CommandOutcome> RecallAsync(string cameraId, string shotId)
    {
        Calls.Add($"recall {cameraId} {shotId}");
        return Task.FromResult(Outcome(cameraId, CameraCommand.Recall(shotId)));
    }

    public Task<CommandOutcome> ConfirmAsync(string token, string cameraId, CameraCommand command)
    {
        ConfirmedTokens.Add(token);
        Calls.Add($"confirm {token} {cameraId}");
        return Task.FromResult(
            ConfirmOutcome ?? new CommandOutcome.Applied("Applied: the named command.", []));
    }

    public void Cancel(string token) => CancelledTokens.Add(token);

    public CameraStatus Status(string cameraId) =>
        Statuses.TryGetValue(cameraId, out var status)
            ? status
            : new CameraStatus(cameraId, null, null);

    public List<IReadOnlyList<ShotConfig>> ReloadedShots { get; } = [];

    public void ReloadShots(IReadOnlyList<ShotConfig> shots) => ReloadedShots.Add(shots);

    private CommandOutcome Outcome(string cameraId, CameraCommand command)
    {
        if (Refusal?.Invoke(command) is { } reason)
        {
            return new CommandOutcome.Refused(reason);
        }

        if (LiveCameras.Contains(cameraId) || Confirmation is not null)
        {
            var request = Confirmation ?? new ConfirmationRequest(
                "token-1",
                cameraId,
                command,
                $"{cameraId.ToUpperInvariant()} IS ON LIVE",
                "The Live picture will move while you do it.",
                "Yes — move the Live picture",
                "Cancel — leave the camera alone",
                DateTimeOffset.UtcNow.AddSeconds(5));
            return new CommandOutcome.NeedsConfirmation(request);
        }

        return new CommandOutcome.Applied($"Applied: {command.GetType().Name} on {cameraId}.", []);
    }
}

/// <summary>
/// The screen's whole Follow port, faked for headless panel tests. It mirrors the production
/// runtime's observable behaviour: a refused start leaves the snapshot Unavailable with the same
/// reason, a Live start waits for confirmation, and a stop clears the session with a named cause
/// and delivery.
/// </summary>
internal sealed class FakeFollowRuntime : IFollowRuntime
{
    private readonly Dictionary<string, FollowCameraState> _states = new(StringComparer.Ordinal);

    public List<string> StartCalls { get; } = [];

    public List<string> StopCalls { get; } = [];

    public List<(string Token, string CameraId, CameraCommand Command)> ConfirmCalls { get; } = [];

    public List<string> CancelCalls { get; } = [];

    public Dictionary<string, string> StartRefusals { get; } = new(StringComparer.Ordinal);

    public Func<string, string?>? StartRefusal { get; set; }

    public Func<string, ConfirmationRequest?>? StartConfirmation { get; set; }

    public CommandOutcome? ConfirmOutcome { get; set; }

    public CommandOutcome? StopOutcome { get; set; }

    public bool StartEstimated { get; set; }

    public ShotSize DefaultStartShotSize { get; set; } = ShotSize.Waist;

    public int DisposeCalls { get; private set; }

    public bool Disposed { get; private set; }

    public Action? OnDispose { get; set; }

    public FollowCameraState Snapshot(string cameraId) =>
        _states.TryGetValue(cameraId, out var state) ? state : FollowCameraState.Off(cameraId);

    public IReadOnlyList<FollowCameraState> Snapshots => _states.Values.ToArray();

    public IReadOnlyList<string> FollowingCameras =>
        _states.Where(pair => pair.Value.IsFollowing).Select(pair => pair.Key).ToArray();

    public void SetState(
        string cameraId,
        FollowState state,
        ShotSize? size = null,
        bool estimated = false,
        string? reason = null,
        SafetyStopCause? cause = null)
    {
        IReadOnlyList<EstimatedGeometryField> fields = estimated
            ? [new EstimatedGeometryField("zoom.hfovEstimateDegrees", "declared estimate (test)")]
            : [];
        _states[cameraId] = new FollowCameraState(
            cameraId,
            state,
            size,
            estimated,
            fields,
            reason,
            cause,
            null,
            null,
            null,
            null,
            null);
    }

    public Task<CommandOutcome> StartAsync(string cameraId, CancellationToken cancellationToken = default)
    {
        StartCalls.Add(cameraId);

        var refusal = StartRefusals.TryGetValue(cameraId, out var configured)
            ? configured
            : StartRefusal?.Invoke(cameraId);
        if (refusal is not null)
        {
            SetState(cameraId, FollowState.Unavailable, reason: refusal);
            return Task.FromResult<CommandOutcome>(new CommandOutcome.Refused(refusal));
        }

        if (StartConfirmation?.Invoke(cameraId) is { } request)
        {
            return Task.FromResult<CommandOutcome>(new CommandOutcome.NeedsConfirmation(request));
        }

        SetState(cameraId, FollowState.Following, DefaultStartShotSize, StartEstimated);
        return Task.FromResult<CommandOutcome>(
            new CommandOutcome.Applied($"Applied: Follow started on {cameraId}.", []));
    }

    public Task<CommandOutcome> ConfirmStartAsync(
        string token,
        string cameraId,
        CameraCommand command,
        CancellationToken cancellationToken = default)
    {
        ConfirmCalls.Add((token, cameraId, command));
        if (ConfirmOutcome is { } forced)
        {
            if (forced is CommandOutcome.Applied)
            {
                SetState(cameraId, FollowState.Following, DefaultStartShotSize, StartEstimated);
            }

            return Task.FromResult(forced);
        }

        SetState(cameraId, FollowState.Following, DefaultStartShotSize, StartEstimated);
        return Task.FromResult<CommandOutcome>(
            new CommandOutcome.Applied($"Applied: Follow started on {cameraId}.", []));
    }

    public void CancelStart(string token) => CancelCalls.Add(token);

    public Task<CommandOutcome> StopAsync(string cameraId, CancellationToken cancellationToken = default)
    {
        StopCalls.Add(cameraId);
        if (StopOutcome is { } forced)
        {
            if (forced is CommandOutcome.Applied)
            {
                SetStopped(cameraId);
            }

            return Task.FromResult(forced);
        }

        SetStopped(cameraId);
        return Task.FromResult<CommandOutcome>(new CommandOutcome.Applied(
            $"Applied: stop Follow on {cameraId} (VolunteerStop). " +
            "the volunteer stopped Follow. The camera acknowledged the stop.",
            [],
            SafetyStopCause.VolunteerStop,
            SafetyStopDelivery.Delivered));
    }

    private void SetStopped(string cameraId)
    {
        var current = Snapshot(cameraId);
        SetState(
            cameraId,
            FollowState.Stopped,
            current.ShotSize,
            current.Estimated,
            "the volunteer stopped Follow",
            SafetyStopCause.VolunteerStop);
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        Disposed = true;
        OnDispose?.Invoke();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakePreviewSource : IPreviewSource
{
    public required string CameraId { get; init; }

    public required string NdiName { get; init; }

    public PreviewSourceState State { get; set; } = PreviewSourceState.Receiving;

    public long DroppedFrames { get; set; }

    public string? LastError { get; set; }

    public PreviewFrame? NextFrame { get; set; }

    public List<string> Calls { get; } = [];

    public bool Start()
    {
        Calls.Add("start");
        return State is PreviewSourceState.Receiving or PreviewSourceState.Connecting;
    }

    public void Stop() => Calls.Add("stop");

    public PreviewFrame? TryReceive(TimeSpan timeout)
    {
        var frame = NextFrame;
        NextFrame = null;
        return frame;
    }

    public void Dispose()
    {
    }
}

internal sealed record LogEntry(
    ShoresVid.Core.Logging.LogLevel Level,
    string EventName,
    string Message,
    IReadOnlyDictionary<string, object?>? Fields);

internal sealed class RecordingLog : ShoresVid.Core.Logging.IAppLog
{
    private readonly object _gate = new();
    private readonly List<LogEntry> _events = [];

    public IReadOnlyList<LogEntry> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public bool IsEnabled(ShoresVid.Core.Logging.LogLevel level) => true;

    public void Write(
        ShoresVid.Core.Logging.LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        lock (_gate)
        {
            _events.Add(new LogEntry(level, eventName, message, fields));
        }
    }
}

internal sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// A clock the test moves by hand, including the Follow runtime's 10 Hz timer, so an end-to-end
/// app test can drive the real runtime and command service without waiting on wall time.
/// </summary>
internal sealed class ManualTestClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];

    public DateTimeOffset Now { get; private set; } = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Now.UtcTicks;

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        var target = Now + by;

        while (true)
        {
            ManualTimer? due;
            lock (_gate)
            {
                due = _timers
                    .Where(timer => timer.DueAt is { } at && at <= target)
                    .OrderBy(timer => timer.DueAt)
                    .FirstOrDefault();

                if (due is null)
                {
                    Now = target;
                    return;
                }

                Now = due.DueAt!.Value;
                if (due.Period is { } period && period > TimeSpan.Zero)
                {
                    due.DueAt = Now + period;
                }
                else
                {
                    due.DueAt = null;
                    _timers.Remove(due);
                }
            }

            due.Fire();
        }
    }

    private sealed class ManualTimer(ManualTestClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? DueAt { get; set; }

        public TimeSpan? Period { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
                Period = period == Timeout.InfiniteTimeSpan ? null : period;

                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    DueAt = null;
                }
                else
                {
                    DueAt = clock.Now + dueTime;
                    clock._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose()
        {
            lock (clock._gate)
            {
                DueAt = null;
                clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void Fire() => callback(state);
    }
}

internal sealed class FakeCameraTransport : ICameraTransport
{
    public required string CameraId { get; init; }

    public CameraConnectionState State { get; set; } = CameraConnectionState.Online;

    public CameraPosition? LastPosition { get; set; }

    public List<ushort> Zooms { get; } = [];

    public List<ushort> Moves { get; } = [];

    public int StopCalls { get; private set; }

    public event EventHandler<CameraStateChangedEventArgs>? StateChanged;

    public void SetState(CameraConnectionState next)
    {
        var previous = State;
        State = next;
        StateChanged?.Invoke(this, new CameraStateChangedEventArgs(previous, next));
    }

    public Task<CameraMoveResult> MoveToAsync(
        ushort panCounts,
        ushort tiltCounts,
        byte panSpeed = 10,
        byte tiltSpeed = 10,
        CancellationToken cancellationToken = default)
    {
        Moves.Add(panCounts);
        return Task.FromResult(Completed);
    }

    public Task<CameraMoveResult> ZoomToAsync(
        ushort zoomCounts,
        CancellationToken cancellationToken = default)
    {
        Zooms.Add(zoomCounts);
        return Task.FromResult(Completed);
    }

    public Task<CameraMoveResult> FollowSteerAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Completed);

    public Task<CameraMoveResult> StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        return Task.FromResult(Completed);
    }

    public Task<CameraPosition?> PollPositionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(LastPosition);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static CameraMoveResult Completed => new(CameraMoveOutcome.Completed, "the fake camera completed the move");
}

internal sealed class FakePerceptionPort : IPerceptionPort
{
    private readonly HashSet<string> _following = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PerceptionCameraStatus> _statuses = new(StringComparer.Ordinal);

    public PerceptionAvailability Availability { get; set; } =
        PerceptionAvailability.Ready(PerceptionExecutionProvider.Cpu);

    public Task<PerceptionAvailability> Warmup => Task.FromResult(Availability);

    public List<string> Started { get; } = [];

    public List<string> Stopped { get; } = [];

    public void StartFollowing(PreviewFrameTap tap)
    {
        Started.Add(tap.CameraId);
        _following.Add(tap.CameraId);
        _statuses[tap.CameraId] = new PerceptionCameraStatus(PerceptionCameraState.Fresh);
    }

    public void StopFollowing(string cameraId)
    {
        Stopped.Add(cameraId);
        _following.Remove(cameraId);
        _statuses.Remove(cameraId);
    }

    public IReadOnlyList<PersonObservation>? LatestObservations(
        string cameraId,
        TimeSpan? maxAge = null) =>
        _following.Contains(cameraId) ? [] : null;

    public PerceptionCameraStatus CameraStatus(string cameraId) =>
        _statuses.TryGetValue(cameraId, out var status)
            ? status
            : new PerceptionCameraStatus(PerceptionCameraState.NotFollowing);

    public void Dispose()
    {
    }
}

internal sealed class FakeShotWriter : IShotWriter
{
    public List<string> Calls { get; } = [];

    public ShotSaveResult? Result { get; set; }

    public ShotSaveResult Save(
        string configPath,
        string cameraId,
        string name,
        CameraPosition? position,
        ShotSize? size = null)
    {
        var sizeKey = size switch
        {
            ShotSize.Full => "full",
            ShotSize.Waist => "waist",
            ShotSize.Close => "close",
            _ => "unset",
        };
        Calls.Add(
            $"{configPath}|{cameraId}|{name}|" +
            (position is { } value ? $"{value.PanCounts},{value.TiltCounts},{value.ZoomCounts}" : "null") +
            $"|{sizeKey}");

        return Result ?? new ShotSaveResult(
            ShotSaveStatus.Saved,
            $"Saved “{name}” on {cameraId}.",
            new ShotConfig($"{cameraId}-new", cameraId, name, 1, 2, 3),
            []);
    }
}

internal sealed class FakeSafetyStops : ISafetyStops
{
    public event EventHandler<SafetyStopOutcome>? Stopped;

    public List<string> Begins { get; } = [];

    public List<string> Renews { get; } = [];

    public List<string> Abandons { get; } = [];

    public List<string> Releases { get; } = [];

    public bool RenewResult { get; set; } = true;

    public void BeginHold(string cameraId) => Begins.Add(cameraId);

    public bool Renew(string cameraId)
    {
        Renews.Add(cameraId);
        return RenewResult;
    }

    public void AbandonHold(string cameraId) => Abandons.Add(cameraId);

    public Task<SafetyStopOutcome> ReleaseAsync(
        string cameraId,
        CancellationToken cancellationToken = default)
    {
        Releases.Add(cameraId);
        return Task.FromResult(new SafetyStopOutcome(
            cameraId,
            SafetyStopCause.Released,
            SafetyStopDelivery.Delivered,
            "the fake camera acknowledged the stop"));
    }

    public void Raise(
        SafetyStopCause cause,
        SafetyStopDelivery delivery,
        string detail = "the fake camera answered",
        string cameraId = TestConfig.Cam3) =>
        Stopped?.Invoke(
            this,
            new SafetyStopOutcome(cameraId, cause, delivery, detail));
}

internal static class ScreenFactory
{
    public const string ConfigPath = @"C:\ProgramData\ShoresVid\config.json";

    public static OperatorScreenViewModel Create(
        FakeSwitcher? switcher = null,
        FakeCameraCommands? commands = null,
        Dictionary<string, IPreviewSource>? previews = null,
        FakeClock? clock = null,
        string? previewsUnavailable = "NDI is not installed in this test.",
        ShoresVidConfig? config = null,
        IReadOnlyList<ConfigError>? errors = null,
        bool noConfig = false,
        ISafetyStops? safetyStops = null,
        IShotWriter? shotWriter = null,
        ShoresVid.Core.Logging.IAppLog? log = null,
        IFollowRuntime? follow = null)
    {
        return new OperatorScreenViewModel(
            ConfigPath,
            noConfig ? null : config ?? TestConfig.Create(),
            errors ?? [],
            switcher ?? new FakeSwitcher(),
            commands,
            previews ?? [],
            previewsUnavailable,
            clock ?? new FakeClock(),
            safetyStops: safetyStops,
            shotWriter: shotWriter,
            log: log,
            follow: follow);
    }

    public static FakeClock HealthyClock() => new();

    /// <summary>One 2x2 frame per camera, so a healthy preview has a picture immediately.</summary>
    public static Dictionary<string, IPreviewSource> HealthyPreviews()
    {
        var previews = new Dictionary<string, IPreviewSource>(StringComparer.Ordinal);
        foreach (var id in new[] { TestConfig.Cam1, TestConfig.Maki, TestConfig.Cam3, TestConfig.Cam4 })
        {
            var preview = TestConfig.Preview(id);
            preview.State = PreviewSourceState.Receiving;
            preview.LastError = null;
            preview.NextFrame = Frame();
            previews[id] = preview;
        }

        return previews;
    }

    public static PreviewFrame Frame() => PreviewFrame.Copy(
        width: 2,
        height: 2,
        stride: 8,
        NdiFourCC.Bgra,
        source: new byte[16],
        arrivalTicks: 0);
}

internal static class TestConfig
{
    public const string Cam1 = "cam-1";
    public const string Maki = "cam-2s";
    public const string Cam3 = "cam-3";
    public const string Cam4 = "cam-4";

    public static ShoresVidConfig Create() => new(
        SchemaVersion: 1,
        Switcher: new SwitcherConfig("192.168.10.159", 9910),
        Cameras:
        [
            new CameraConfig(Cam1, "Cam-1", "BirdDog X4 Ultra", "192.168.10.183", CameraKind.Ptz, 1, "CAM1 (NDI)"),
            new CameraConfig(Maki, "Cam-2S Maki", "Maki Ultra", "192.168.10.137", CameraKind.Fixed, 2, "MAKI (NDI)"),
            new CameraConfig(Cam3, "Cam-3", "BirdDog X4 Ultra", "192.168.10.149", CameraKind.Ptz, 3, "CAM3 (NDI)"),
            new CameraConfig(Cam4, "Cam-4", "BirdDog X4 Ultra", "192.168.10.136", CameraKind.Ptz, 4, "CAM4 (NDI)"),
        ],
        CalibrationFile: "C:/ProgramData/ShoresVid/calibration/cameras.json",
        Shots:
        [
            new ShotConfig("cam-1-wide", Cam1, "Wide", 1000, 2000, 3000),
            new ShotConfig("cam-3-waist", Cam3, "Waist – centre", 400, 500, 600),
            new ShotConfig("cam-3-unsaved", Cam3, "Sermon close", null, null, null),
        ],
        Previews: new PreviewsConfig(0),
        Ui: new UiConfig(false),
        Logging: new LoggingConfig(ShoresVid.Core.Logging.LogLevel.Information));

    public static FakeCameraCommands OnlineCommands()
    {
        var commands = new FakeCameraCommands();
        foreach (var id in new[] { Cam1, Cam3, Cam4 })
        {
            commands.Statuses[id] = new CameraStatus(
                id,
                CameraConnectionState.Online,
                new CameraPosition(100, 200, 300));
        }

        commands.Statuses[Maki] = new CameraStatus(Maki, null, null);
        return commands;
    }

    public static FakePreviewSource Preview(string cameraId) => new()
    {
        CameraId = cameraId,
        NdiName = cameraId switch
        {
            Cam1 => "CAM1 (NDI)",
            Maki => "MAKI (NDI)",
            Cam3 => "CAM3 (NDI)",
            _ => "CAM4 (NDI)",
        },
        State = PreviewSourceState.Unavailable,
        LastError = "NDI discovery has not run yet.",
    };
}
