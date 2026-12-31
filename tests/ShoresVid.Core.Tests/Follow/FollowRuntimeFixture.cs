using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;
using ShoresVid.Core.Tests.Actuation;
using ShoresVid.Core.Tests.Cameras;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Closed-loop Follow runtime harness: the real guard-backed command service over fake transports,
/// fake perception producing person observations, real Preview taps fed by a manual clock, and the
/// real runtime. No camera, NDI receiver, model or wall clock is involved.
/// </summary>
internal sealed class FollowRuntimeFixture : IAsyncDisposable
{
    public const string Cam1 = "cam-1";
    public const string Cam3 = "cam-3";
    public const string Cam4 = "cam-4";
    public const string Maki = "cam-2s";

    public FollowRuntimeFixture(
        int live = 1,
        int next = 3,
        IReadOnlyList<ShotConfig>? shots = null,
        CalibrationSet? calibration = null)
    {
        Switcher.Stable(live, next);

        Cameras =
        [
            new(Cam1, "Cam-1", "BirdDog X4 Ultra", "127.0.0.1", CameraKind.Ptz, 1, "CAM1 (NDI)"),
            new(Cam3, "Cam-3", "BirdDog X4 Ultra", "127.0.0.2", CameraKind.Ptz, 3, "CAM3 (NDI)"),
            new(Cam4, "Cam-4", "BirdDog X4 Ultra", "127.0.0.4", CameraKind.Ptz, 4, "CAM4 (NDI)"),
            new(Maki, "Cam-2S Maki", "Maki Ultra", "127.0.0.3", CameraKind.Fixed, 2, "MAKI (NDI)"),
        ];

        Shots = shots ??
        [
            new("full-cam-3", Cam3, "Full", 400, 500, 500, ShotSize.Full),
            new("close-cam-3", Cam3, "Close", 400, 500, 800, ShotSize.Close),
            new("plain-cam-3", Cam3, "Plain", 400, 500, 860),
            new("full-cam-1", Cam1, "Full", 900, 1900, 2900, ShotSize.Full),
        ];

        Calibration = calibration ?? DefaultCalibration();

        Cam1Transport = new FakeCameraTransport
        {
            CameraId = Cam1,
            LastPosition = new CameraPosition(1000, 2000, 3000),
        };
        Cam3Transport = new FakeCameraTransport
        {
            CameraId = Cam3,
            LastPosition = new CameraPosition(500, 600, 700),
        };
        Cam4Transport = new FakeCameraTransport
        {
            CameraId = Cam4,
            LastPosition = new CameraPosition(200, 300, 400),
        };

        Transports = new Dictionary<string, ICameraTransport>(StringComparer.Ordinal)
        {
            [Cam1] = Cam1Transport,
            [Cam3] = Cam3Transport,
            [Cam4] = Cam4Transport,
        };

        Service = new CameraCommandService(
            Switcher,
            Cameras,
            Shots,
            Transports,
            Log,
            Clock,
            calibration: Calibration);

        foreach (var cameraId in new[] { Cam1, Cam3, Cam4 })
        {
            Taps[cameraId] = new PreviewFrameTap(cameraId, Clock);
        }

        Runtime = new FollowRuntime(
            Cameras,
            Shots,
            Switcher,
            Service,
            Perception,
            cameraId => Taps.TryGetValue(cameraId, out var tap) ? tap : null,
            Calibration,
            Log,
            Clock);
    }

    public MutableSwitcher Switcher { get; } = new();

    public ManualClock Clock { get; } = new();

    public RecordingLog Log { get; } = new();

    public IReadOnlyList<CameraConfig> Cameras { get; }

    public IReadOnlyList<ShotConfig> Shots { get; }

    public CalibrationSet? Calibration { get; }

    public FakeCameraTransport Cam1Transport { get; }

    public FakeCameraTransport Cam3Transport { get; }

    public FakeCameraTransport Cam4Transport { get; }

    public IReadOnlyDictionary<string, ICameraTransport> Transports { get; }

    public CameraCommandService Service { get; }

    public FakePerceptionPort Perception { get; } = new();

    public Dictionary<string, PreviewFrameTap> Taps { get; } = new(StringComparer.Ordinal);

    public FollowRuntime Runtime { get; }

    private CameraSafetySupervisor? _supervisor;

    public static CalibrationSet DefaultCalibration() =>
        new(
            [
                CalibrationFor(Cam1),
                CalibrationFor(Cam3),
                CalibrationFor(Cam4),
            ],
            CalibrationSource.File,
            "test-calibration.json");

    public static CameraCalibration CalibrationFor(
        string cameraId,
        bool inverted = false,
        double zoomMax = 16384,
        bool estimated = false)
    {
        var samples = new[] { new HfovSample(0, 60), new HfovSample(zoomMax, 3.5) };
        var calibration = new CameraCalibration(
            Id: cameraId,
            Model: "BirdDog X4 Ultra",
            Ip: "192.168.10.183",
            Mount: new CameraMount("test mount", inverted, HomePanCounts: 0, HomeTiltCounts: 0)
            {
                PositionSpace = "signed",
            },
            Pan: new AxisCalibration(14.4, MinCounts: -2000, MaxCounts: 2000),
            Tilt: new AxisCalibration(14.4, MinCounts: -1000, MaxCounts: 3000),
            Zoom: new ZoomCalibration(zoomMax, samples)
            {
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(15, 15, 15, 15),
            Latency: new LatencyCalibration(null, 0));

        if (!estimated)
        {
            return calibration;
        }

        return calibration with
        {
            UsesEstimatedGeometry = true,
            EstimatedFields =
            [
                new EstimatedGeometryField(
                    "zoom.hfovEstimateDegrees",
                    "ADR 0005 declared vendor curve (test)"),
                new EstimatedGeometryField(
                    "zoom.wideEnd",
                    "assumed from zoom.hfovEstimateDegrees direction (test)"),
            ],
            Zoom = calibration.Zoom with
            {
                HfovIsEstimated = true,
                HfovEstimateSource = "ADR 0005 declared vendor curve (test)",
            },
        };
    }

    public CameraSafetySupervisor AttachSupervisor()
    {
        _supervisor ??= new CameraSafetySupervisor(
            Service,
            Switcher,
            Log,
            Clock,
            new SafetyOptions
            {
                LeaseLifetime = TimeSpan.FromMilliseconds(500),
                ShutdownBudget = TimeSpan.FromSeconds(2),
            });
        return _supervisor;
    }

    public void PublishFresh(string cameraId)
    {
        var tap = Taps[cameraId];
        var pixels = new byte[64 * 4 * 36];
        using var frame = PreviewFrame.Copy(
            64,
            36,
            64 * 4,
            NdiFourCC.Bgra,
            pixels,
            Clock.GetTimestamp());
        tap.Publish(frame);
    }

    public void Advance(TimeSpan by) => Clock.Advance(by);

    public void AdvanceTick() => Clock.Advance(TimeSpan.FromMilliseconds(100));

    public async Task<CommandOutcome> StartOnNextAsync(string cameraId)
    {
        PublishFresh(cameraId);
        var outcome = await Runtime.StartAsync(cameraId);
        Assert.IsType<CommandOutcome.Applied>(outcome);
        return outcome;
    }

    public async Task<CommandOutcome> StartOnLiveAsync(string cameraId)
    {
        PublishFresh(cameraId);
        var prompt = await Runtime.StartAsync(cameraId);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        return await Runtime.ConfirmStartAsync(request.Token, request.CameraId, request.Command);
    }

    public PersonObservation Observe(
        double centreX,
        (byte B, byte G, byte R) colour,
        double top = 110,
        double width = 35,
        double height = 100,
        double? eyeY = null)
    {
        var person = TrackerTestScene.Centred(centreX, top: top, width: width, height: height, eyeY: eyeY);
        var frame = TrackerTestScene.Frame((person.Box, colour));
        var appearance = SpatialHsvHistogram.Compute(
            frame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height,
            person.Box,
            TrackerOptions.Default);
        return person with { Appearance = appearance };
    }

    public PersonObservation ObserveStandingAtWaist(double centreX, double eyeY)
    {
        // A 259.2 px person is exactly the default waist shot scale on the 640x360 Preview.
        var height = FramingRule.WaistShotScale * PreviewGeometry.DefaultHeight;
        var top = (PreviewGeometry.DefaultHeight - height) / 2.0;
        var box = new PersonBox(centreX - 30, top, centreX + 30, top + height);
        var keypoints = new PoseKeypoint[PersonObservation.CocoKeypointCount];
        for (var i = 0; i < keypoints.Length; i++)
        {
            keypoints[i] = new PoseKeypoint(0, 0, 0);
        }

        keypoints[PersonObservation.LeftEye] = new PoseKeypoint(centreX, eyeY, 0.9);
        keypoints[PersonObservation.RightEye] = new PoseKeypoint(centreX, eyeY, 0.9);
        var person = new PersonObservation(box, 0.9, keypoints);
        var frame = TrackerTestScene.Frame((box, TrackerTestScene.Red));
        var appearance = SpatialHsvHistogram.Compute(
            frame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height,
            box,
            TrackerOptions.Default);
        return person with { Appearance = appearance };
    }

    public async ValueTask DisposeAsync()
    {
        await Runtime.DisposeAsync();
        if (_supervisor is not null)
        {
            await _supervisor.DisposeAsync();
        }

        foreach (var tap in Taps.Values)
        {
            tap.Dispose();
        }
    }
}

internal sealed class FakePerceptionPort : IPerceptionPort
{
    private readonly Dictionary<string, IReadOnlyList<PersonObservation>?> _observations =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, PerceptionCameraStatus> _statuses =
        new(StringComparer.Ordinal);

    public PerceptionAvailability Availability { get; set; } =
        PerceptionAvailability.Ready(PerceptionExecutionProvider.Cpu);

    public Task<PerceptionAvailability> Warmup => Task.FromResult(Availability);

    public List<string> Started { get; } = [];

    public List<string> Stopped { get; } = [];

    public Dictionary<string, PreviewFrameTap> StartedTaps { get; } = new(StringComparer.Ordinal);

    public void StartFollowing(PreviewFrameTap tap)
    {
        Started.Add(tap.CameraId);
        StartedTaps[tap.CameraId] = tap;
        _statuses[tap.CameraId] = new PerceptionCameraStatus(
            PerceptionCameraState.Stale,
            "no fresh observation has arrived (stale or missing Picture)");
    }

    public void StopFollowing(string cameraId)
    {
        Stopped.Add(cameraId);
        _observations.Remove(cameraId);
        _statuses.Remove(cameraId);
    }

    public IReadOnlyList<PersonObservation>? LatestObservations(string cameraId, TimeSpan? maxAge = null) =>
        _observations.TryGetValue(cameraId, out var observations) ? observations : null;

    public PerceptionCameraStatus CameraStatus(string cameraId) =>
        _statuses.TryGetValue(cameraId, out var status)
            ? status
            : new PerceptionCameraStatus(PerceptionCameraState.NotFollowing);

    public void SetObservations(string cameraId, IReadOnlyList<PersonObservation>? observations)
    {
        _observations[cameraId] = observations;
        _statuses[cameraId] = observations is null
            ? new PerceptionCameraStatus(
                PerceptionCameraState.Stale,
                "the Picture is stale or missing")
            : new PerceptionCameraStatus(PerceptionCameraState.Fresh);
    }

    public void SetFault(string cameraId, string reason)
    {
        _observations[cameraId] = null;
        _statuses[cameraId] = new PerceptionCameraStatus(PerceptionCameraState.Faulted, reason);
    }

    public void Dispose()
    {
    }
}
