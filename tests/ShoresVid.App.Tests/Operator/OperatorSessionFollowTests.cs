using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The app session wires the Core Follow runtime with its switcher, command service, safety
/// supervisor, Preview frame taps and perception, and disposes the Follow loops before the safety
/// supervisor's Quit stop. No camera, ATEM, NDI source or model is needed.
/// </summary>
public sealed class OperatorSessionFollowTests : IDisposable
{
    private const string FixedOnlyConfig = """
        {
          "schemaVersion": 1,
          "switcher": { "host": "127.0.0.1", "port": 9910 },
          "cameras": [
            {
              "id": "cam-2s",
              "name": "Cam-2S Maki",
              "model": "Maki Ultra",
              "host": "127.0.0.1",
              "kind": "fixed",
              "switcherInput": 2,
              "ndiName": "MAKI (NDI)"
            }
          ],
          "calibrationFile": "calibration/cameras.json",
          "shots": [],
          "previews": { "bandwidth": 0 },
          "ui": { "kiosk": false },
          "logging": { "level": "Information" }
        }
        """;

    private const string CameraConfig = """
        {
          "schemaVersion": 1,
          "switcher": { "host": "127.0.0.1", "port": 9910 },
          "cameras": [
            {
              "id": "cam-3",
              "name": "Cam-3",
              "model": "BirdDog X4 Ultra",
              "host": "127.0.0.1",
              "kind": "ptz",
              "switcherInput": 3,
              "ndiName": "CAM3 (NDI)"
            }
          ],
          "calibrationFile": "calibration/cameras.json",
          "shots": [],
          "previews": { "bandwidth": 0 },
          "ui": { "kiosk": false },
          "logging": { "level": "Information" }
        }
        """;

    private const string CalibrationJson = """
        {
          "schemaVersion": 1,
          "measuredAt": null,
          "tool": "tests",
          "notes": null,
          "cameras": [
            {
              "id": "cam-3",
              "model": "BirdDog X4 Ultra",
              "ip": "127.0.0.1",
              "fixed": false,
              "status": "uncalibrated"
            }
          ]
        }
        """;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "shoresvid-app-follow-" + Guid.NewGuid().ToString("n"));

    public OperatorSessionFollowTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "calibration"));
        File.WriteAllText(Path.Combine(_root, "calibration", "cameras.json"), CalibrationJson);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Session_start_constructs_the_real_Follow_runtime_and_expresses_missing_models_without_blocking_the_screen()
    {
        var configPath = WriteConfig("fixed.json", FixedOnlyConfig);
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        switcher.Stable(1, 2);

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher, Path.Combine(_root, "missing-models")));

        Assert.IsType<FollowRuntime>(session.Follow);
        Assert.Same(session.Follow, session.Screen.FollowPort);
        Assert.NotNull(session.Commands);
        var row = Assert.Single(session.Screen.Follow.Rows);
        Assert.True(row.IsFixed);
        Assert.False(row.ShowsStart);

        await session.Screen.StartFollowAsync();

        Assert.Contains("fixed", session.Screen.NoticeText, StringComparison.OrdinalIgnoreCase);
        Assert.Single(session.Screen.Sources);
    }

    [Fact]
    public async Task Session_start_wires_the_Follow_runtime_with_switcher_service_safety_previews_and_perception()
    {
        var configPath = WriteConfig("wired.json", FixedOnlyConfig);
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        switcher.Stable(1, 2);
        var fakeFollow = new FakeFollowRuntime();
        OperatorSessionFollowWiring? wiring = null;

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(
                switcher,
                Path.Combine(_root, "missing-models"),
                followWiring =>
                {
                    wiring = followWiring;
                    return fakeFollow;
                }));

        Assert.NotNull(wiring);
        Assert.Same(switcher, wiring!.Switcher);
        Assert.Same(session.Commands, wiring.Commands);
        Assert.NotNull(wiring.Safety);
        Assert.Same(session.Perception, wiring.Perception);
        Assert.NotNull(wiring.Previews);
        Assert.NotNull(wiring.Calibration);
        Assert.Same(fakeFollow, session.Follow);
        Assert.Same(fakeFollow, session.Screen.FollowPort);
    }

    [Fact]
    public async Task Session_disposes_the_Follow_runtime_before_the_safety_supervisor_Quit_stop()
    {
        var configPath = WriteConfig("shutdown.json", CameraConfig);
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        switcher.Stable(1, 3);
        var fakeFollow = new FakeFollowRuntime
        {
            OnDispose = () => log.Information("test.follow.disposed", "fake Follow runtime disposed"),
        };

        var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(
                switcher,
                Path.Combine(_root, "missing-models"),
                _ => fakeFollow));

        await session.DisposeAsync();

        Assert.True(fakeFollow.Disposed);
        var disposeIndex = IndexOf(log, "test.follow.disposed");
        var safetyStopIndex = IndexOf(log, "safety.stop");
        Assert.True(
            disposeIndex < safetyStopIndex,
            $"Follow disposal ({disposeIndex}) must precede the safety Quit stop ({safetyStopIndex}).");
        Assert.Contains(
            log.Events.Skip(safetyStopIndex).Where(entry => entry.EventName == "safety.stop"),
            entry => entry.Fields!["cause"] as string == "Quit");
        Assert.NotNull(session.PreviewShutdownReport);
    }

    [Fact]
    public async Task Screen_Follow_start_reaches_the_real_runtime_and_logs_the_refusal_reason()
    {
        var configPath = WriteConfig("refusal.json", CameraConfig);
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        switcher.Stable(1, 3);

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher, Path.Combine(_root, "missing-models")));

        await session.Screen.StartFollowAsync();

        var refused = Assert.Single(log.Events, entry => entry.EventName == "follow.start.refused");
        Assert.Equal("cam-3", refused.Fields!["camera"]);
        Assert.Equal("Refused", refused.Fields["outcome"]);
        Assert.Contains("Cam-3", session.Screen.NoticeText);
        Assert.False(session.Screen.Sources.Single(source => source.Id == "cam-3").IsFollowing);
    }

    private string WriteConfig(string name, string json)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static int IndexOf(RecordingLog log, string eventName)
    {
        for (var index = 0; index < log.Events.Count; index++)
        {
            if (log.Events[index].EventName == eventName)
            {
                return index;
            }
        }

        Assert.Fail($"Expected log event '{eventName}' was not written.");
        return -1;
    }

    private static OperatorSessionTestPorts TestPorts(
        ISwitcherState switcher,
        string modelsDirectory,
        Func<OperatorSessionFollowWiring, IFollowRuntime>? createFollowRuntime = null) =>
        new(
            CreateSwitcher: () => switcher,
            NdiRuntimeOptions: new NdiRuntimeOptions(SearchDirectories: []),
            ModelsDirectory: modelsDirectory,
            CreateFollowRuntime: createFollowRuntime);
}
