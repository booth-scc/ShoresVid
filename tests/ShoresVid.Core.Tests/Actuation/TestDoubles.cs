using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Switcher;
using ShoresVid.Core.Tests.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

internal sealed class MutableSwitcher : ISwitcherState
{
    public SwitcherSnapshot Current { get; set; } = SwitcherSnapshots.Unknown();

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
        OnAirInputs: [],
        LastKnown: null,
        UpdatedAt: null,
        Age: null);
}

internal sealed class ManualClock : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

internal sealed record PanTiltCall(ushort PanCounts, ushort TiltCounts, byte PanSpeed, byte TiltSpeed);

internal sealed class FakeCameraTransport : ICameraTransport
{
    public required string CameraId { get; init; }

    public CameraConnectionState State { get; set; } = CameraConnectionState.Online;

    public CameraPosition? LastPosition { get; set; }

    public CameraMoveResult MoveResult { get; set; } =
        new(CameraMoveOutcome.Completed, "the fake camera completed the move");

    public List<PanTiltCall> Moves { get; } = [];

    public List<ushort> Zooms { get; } = [];

    public int StopCalls { get; private set; }

    public event EventHandler<CameraStateChangedEventArgs>? StateChanged
    {
        add { }
        remove { }
    }

    public Task<CameraMoveResult> MoveToAsync(
        ushort panCounts,
        ushort tiltCounts,
        byte panSpeed = 10,
        byte tiltSpeed = 10,
        CancellationToken cancellationToken = default)
    {
        Moves.Add(new PanTiltCall(panCounts, tiltCounts, panSpeed, tiltSpeed));
        return Task.FromResult(MoveResult);
    }

    public Task<CameraMoveResult> ZoomToAsync(
        ushort zoomCounts,
        CancellationToken cancellationToken = default)
    {
        Zooms.Add(zoomCounts);
        return Task.FromResult(MoveResult);
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        return Task.CompletedTask;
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
        CameraConnectionState state = CameraConnectionState.Online)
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

        Shots = new ShotConfig[]
        {
            new("wide-cam-1", Cam1, "Wide", 900, 1900, 2000),
            new("close-cam-1", Cam1, "Close – lectern", 1100, 2100, 4000),
            new("wide-cam-3", Cam3, "Wide", 400, 500, 600),
            new("unsaved-cam-3", Cam3, "Not saved yet", null, null, null),
        };

        Service = new CameraCommandService(
            Switcher,
            Cameras,
            Shots,
            Transports,
            Log,
            Clock);
    }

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
