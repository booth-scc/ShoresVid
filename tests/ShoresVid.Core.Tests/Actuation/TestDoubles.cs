using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Switcher;
using ShoresVid.Core.Tests.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

internal sealed class MutableSwitcher : ISwitcherState
{
    private SwitcherSnapshot _current = SwitcherSnapshots.Unknown();

    public SwitcherSnapshot Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke(this, value);
        }
    }

    public event EventHandler<SwitcherSnapshot>? Changed;

    public void Stable(int live, int next) => Current = SwitcherSnapshots.Stable(live, next);

    public void InTransition(int live, int next) => Current = SwitcherSnapshots.InTransition(live, next);

    public void Unknown() => Current = SwitcherSnapshots.Unknown();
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

    public static SwitcherSnapshot Unknown() => new(
        SwitcherConnection.Disconnected,
        SwitcherPhase.Unknown,
        Live: null,
        Next: null,
        LiveInputs: [],
        LastKnown: null,
        UpdatedAt: null,
        Age: null);
}

/// <summary>
/// A clock the test moves by hand, including the timers the code under test creates with it.
/// No test waits on the wall clock: <see cref="Advance"/> fires every timer that became due.
/// </summary>
internal sealed class ManualClock : TimeProvider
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

    private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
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

internal sealed record PanTiltCall(ushort PanCounts, ushort TiltCounts, byte PanSpeed, byte TiltSpeed);

internal sealed record FollowSteerCall(int PanVelocity, int TiltVelocity, int ZoomCounts);

internal sealed class FakeCameraTransport : ICameraTransport
{
    public required string CameraId { get; init; }

    public CameraConnectionState State { get; set; } = CameraConnectionState.Online;

    public CameraPosition? LastPosition { get; set; }

    public CameraMoveResult MoveResult { get; set; } =
        new(CameraMoveOutcome.Completed, "the fake camera completed the move");

    public CameraMoveResult StopResult { get; set; } =
        new(CameraMoveOutcome.Completed, "the fake camera completed the stop");

    /// <summary>Moves this fake pretends are queued; a stop drops them, as the real transport does.</summary>
    public int QueuedMoves { get; set; }

    public int DroppedMoves { get; private set; }

    /// <summary>When set, a stop waits on this task and ignores the token, like a wedged transport.</summary>
    public Task<CameraMoveResult>? StopWaitsFor { get; set; }

    /// <summary>When set, StopAsync faults with this exception.</summary>
    public Exception? StopThrows { get; set; }

    public List<PanTiltCall> Moves { get; } = [];

    public List<ushort> Zooms { get; } = [];

    public List<FollowSteerCall> Steers { get; } = [];

    public List<string> Operations { get; } = [];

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
        Moves.Add(new PanTiltCall(panCounts, tiltCounts, panSpeed, tiltSpeed));
        Operations.Add($"move {panCounts} {tiltCounts}");
        return Task.FromResult(MoveResult);
    }

    public Task<CameraMoveResult> ZoomToAsync(
        ushort zoomCounts,
        CancellationToken cancellationToken = default)
    {
        Zooms.Add(zoomCounts);
        Operations.Add($"zoom {zoomCounts}");
        return Task.FromResult(MoveResult);
    }

    public Task<CameraMoveResult> FollowSteerAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default)
    {
        Steers.Add(new FollowSteerCall(panVelocity, tiltVelocity, zoomCounts));
        Operations.Add($"steer {panVelocity} {tiltVelocity} {zoomCounts}");
        return Task.FromResult(MoveResult);
    }

    public Task<CameraMoveResult> StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        Operations.Add("stop");
        DroppedMoves += QueuedMoves;
        QueuedMoves = 0;
        if (StopThrows is { } exception)
        {
            return Task.FromException<CameraMoveResult>(exception);
        }

        return StopWaitsFor ?? Task.FromResult(StopResult);
    }

    public Task<CameraPosition?> PollPositionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(LastPosition);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class GuardFixture
{
    public const string Cam1 = "cam-1";
    public const string Cam3 = "cam-3";
    public const string Maki = "cam-2s";

    public GuardFixture(
        int live = 1,
        int next = 3,
        CameraConnectionState state = CameraConnectionState.Online,
        IReadOnlyList<ShotConfig>? shots = null,
        CalibrationSet? calibration = null)
    {
        Switcher = new MutableSwitcher();
        Switcher.Stable(live, next);
        Clock = new ManualClock();
        Log = new RecordingLog();

        Cam1Transport = new FakeCameraTransport
        {
            CameraId = Cam1,
            State = state,
            LastPosition = new CameraPosition(1000, 2000, 3000),
        };
        Cam3Transport = new FakeCameraTransport
        {
            CameraId = Cam3,
            State = state,
            LastPosition = new CameraPosition(500, 600, 700),
        };

        Transports = new Dictionary<string, ICameraTransport>(StringComparer.Ordinal)
        {
            [Cam1] = Cam1Transport,
            [Cam3] = Cam3Transport,
        };

        Cameras = new CameraConfig[]
        {
            new(Cam1, "Cam-1", "BirdDog X4 Ultra", "127.0.0.1", CameraKind.Ptz, 1, "CAM1 (NDI)"),
            new(Cam3, "Cam-3", "BirdDog X4 Ultra", "127.0.0.2", CameraKind.Ptz, 3, "CAM3 (NDI)"),
            new(Maki, "Cam-2S Maki", "Maki Ultra", "127.0.0.3", CameraKind.Fixed, 2, "MAKI (NDI)"),
        };

        Shots = shots ?? new ShotConfig[]
        {
            new("wide-cam-1", Cam1, "Wide", 900, 1900, 2000, ShotSize.Full),
            new("close-cam-1", Cam1, "Close – lectern", 1100, 2100, 4000, ShotSize.Close),
            new("wide-cam-3", Cam3, "Wide", 400, 500, 600, ShotSize.Waist),
            new("unsaved-cam-3", Cam3, "Not saved yet", null, null, null),
        };

        Service = new CameraCommandService(
            Switcher,
            Cameras,
            Shots,
            Transports,
            Log,
            Clock,
            calibration: calibration ?? DefaultCalibration());
    }

    /// <summary>A complete signed calibration whose pan/tilt travel contains the fixture positions.</summary>
    public static CameraCalibration CalibrationFor(string cameraId, bool inverted = false, double zoomMax = 16384) =>
        new(
            Id: cameraId,
            Model: "BirdDog X4 Ultra",
            Ip: "192.168.10.183",
            Mount: new CameraMount("test mount", inverted, HomePanCounts: 0, HomeTiltCounts: 0)
            {
                PositionSpace = "signed",
            },
            Pan: new AxisCalibration(14.4, MinCounts: -2000, MaxCounts: 2000),
            Tilt: new AxisCalibration(14.4, MinCounts: -1000, MaxCounts: 3000),
            Zoom: new ZoomCalibration(
                zoomMax,
                [new HfovSample(0, 60), new HfovSample(zoomMax, 3.5)])
            {
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(15, 15, 15, 15),
            Latency: new LatencyCalibration(null, 0));

    public static CalibrationSet DefaultCalibration() =>
        new(
            [CalibrationFor(Cam1), CalibrationFor(Cam3)],
            CalibrationSource.File,
            "test-calibration.json");

    public MutableSwitcher Switcher { get; }

    public ManualClock Clock { get; }

    public RecordingLog Log { get; }

    public FakeCameraTransport Cam1Transport { get; }

    public FakeCameraTransport Cam3Transport { get; }

    public IReadOnlyDictionary<string, ICameraTransport> Transports { get; }

    public IReadOnlyList<CameraConfig> Cameras { get; }

    public IReadOnlyList<ShotConfig> Shots { get; }

    public CameraCommandService Service { get; }
}
