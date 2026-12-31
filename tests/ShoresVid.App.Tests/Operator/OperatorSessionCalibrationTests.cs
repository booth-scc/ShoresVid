using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The app composition loads the calibration file named by <c>calibrationFile</c> and injects the
/// resulting <see cref="CalibrationSet"/> into the camera command service, whose guard uses it for
/// calibrated Follow travel. If the file becomes unreadable after config validation, the session
/// still opens for manual controls and logs the named warning instead of inventing a calibration.
/// </summary>
public sealed class OperatorSessionCalibrationTests : IDisposable
{
    private const string ConfigJson = """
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

    private const string CalibrationJson = """
        {
          "schemaVersion": 1,
          "measuredAt": null,
          "tool": "tests",
          "notes": null,
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "ip": "192.168.10.183",
              "fixed": false,
              "status": "uncalibrated"
            }
          ]
        }
        """;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "shoresvid-app-session-" + Guid.NewGuid().ToString("n"));
    private readonly string _configPath;
    private readonly string _calibrationPath;

    public OperatorSessionCalibrationTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "calibration"));
        _configPath = Path.Combine(_root, "config.json");
        _calibrationPath = Path.Combine(_root, "calibration", "cameras.json");
        File.WriteAllText(_configPath, ConfigJson);
        File.WriteAllText(_calibrationPath, CalibrationJson);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    [Fact]
    public async Task Session_start_loads_the_configured_calibration_and_the_guard_holds_it()
    {
        var loaded = ConfigLoader.Load(_configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        Assert.Equal(_calibrationPath, loaded.CalibrationPath);
        var startup = new AppStartup(_configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher));

        var service = Assert.IsType<CameraCommandService>(session.Commands);
        var calibration = service.Calibration;
        Assert.NotNull(calibration);
        Assert.Equal(CalibrationSource.File, calibration!.Source);
        Assert.Equal(_calibrationPath, calibration.FilePath);
        Assert.Equal("cam-1", Assert.Single(calibration.Cameras).Id);
        Assert.DoesNotContain(log.Events, entry => entry.EventName == "calibration.load.failed");
    }

    [Fact]
    public async Task Session_start_logs_calibration_load_failed_and_still_starts_when_the_file_is_malformed()
    {
        var loaded = ConfigLoader.Load(_configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(_configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        File.WriteAllText(_calibrationPath, "{ not valid json");
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher));

        var warning = Assert.Single(log.Events, entry => entry.EventName == "calibration.load.failed");
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(_calibrationPath, warning.Message);
        Assert.NotNull(warning.Fields);
        Assert.Equal(_calibrationPath, warning.Fields!["path"]);
        Assert.Contains("not valid JSON", (string)warning.Fields["reason"]!);
        Assert.Null(Assert.IsType<CameraCommandService>(session.Commands).Calibration);
        Assert.Single(session.Screen.Sources);
    }

    [Fact]
    public async Task Session_start_logs_calibration_load_failed_and_still_starts_when_the_file_is_missing()
    {
        var loaded = ConfigLoader.Load(_configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(_configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        File.Delete(_calibrationPath);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher));

        var warning = Assert.Single(log.Events, entry => entry.EventName == "calibration.load.failed");
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(_calibrationPath, warning.Message);
        Assert.NotNull(warning.Fields);
        Assert.Equal(_calibrationPath, warning.Fields!["path"]);
        Assert.Contains("does not exist", (string)warning.Fields["reason"]!);
        Assert.Null(Assert.IsType<CameraCommandService>(session.Commands).Calibration);
        Assert.Single(session.Screen.Sources);
    }

    [Fact]
    public async Task Session_start_logs_calibration_load_failed_and_still_starts_when_the_file_is_unreadable()
    {
        var loaded = ConfigLoader.Load(_configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(_configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();

        await using var locked = new FileStream(_calibrationPath, FileMode.Open, FileAccess.Read, FileShare.None);
        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: TestPorts(switcher));

        var warning = Assert.Single(log.Events, entry => entry.EventName == "calibration.load.failed");
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(_calibrationPath, warning.Message);
        Assert.NotNull(warning.Fields);
        Assert.Equal(_calibrationPath, warning.Fields!["path"]);
        Assert.Contains("could not be read", (string)warning.Fields["reason"]!);
        Assert.Null(Assert.IsType<CameraCommandService>(session.Commands).Calibration);
        Assert.Single(session.Screen.Sources);
    }

    private static OperatorSessionTestPorts TestPorts(ISwitcherState switcher) =>
        new(
            CreateSwitcher: () => switcher,
            NdiRuntimeOptions: new NdiRuntimeOptions(SearchDirectories: []),
            ModelsDirectory: Path.Combine(
                Path.GetTempPath(),
                "shoresvid-missing-models-" + Guid.NewGuid().ToString("n")));
}
