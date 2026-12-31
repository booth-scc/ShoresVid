using ShoresVid.App.Operator;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The app session pre-warms perception off the UI thread at startup. Missing models are a named
/// availability state; the screen and manual controls still open.
/// </summary>
public sealed class OperatorSessionPerceptionTests : IDisposable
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
        Path.GetTempPath(), "shoresvid-app-perception-" + Guid.NewGuid().ToString("n"));

    public OperatorSessionPerceptionTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "calibration"));
        File.WriteAllText(Path.Combine(_root, "config.json"), ConfigJson);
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
    public async Task Session_start_prewarms_perception_off_the_ui_thread_and_still_starts_with_missing_models()
    {
        var configPath = Path.Combine(_root, "config.json");
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        var missingModels = Path.Combine(_root, "no-models");

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: new OperatorSessionTestPorts(
                CreateSwitcher: () => switcher,
                NdiRuntimeOptions: new NdiRuntimeOptions(SearchDirectories: []),
                ModelsDirectory: missingModels));

        Assert.NotNull(session.Perception);
        var availability = await session.Perception!.Warmup.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(PerceptionStatus.ModelMissing, availability.Status);
        Assert.Equal(PerceptionStatus.ModelMissing, session.Perception.Availability.Status);
        Assert.False(availability.IsReady);
        Assert.Contains("yolox_nano_person_416.onnx", availability.Message);
        Assert.Contains(missingModels, availability.Message);
        Assert.Contains(log.Events, entry => entry.EventName == "perception.prewarm.begin");
        Assert.Contains(log.Events, entry => entry.EventName == "perception.unavailable");
        Assert.Contains(log.Events, entry => entry.EventName == "perception.prewarm.end");
        Assert.Single(session.Screen.Sources);
    }

    [Fact]
    public async Task Session_start_reports_a_named_corrupt_model_reason_and_still_starts()
    {
        var configPath = Path.Combine(_root, "config.json");
        var loaded = ConfigLoader.Load(configPath);
        Assert.True(loaded.IsValid, loaded.DescribeErrors());
        var startup = new AppStartup(configPath, UsedConfigOverride: true, loaded, StartupErrors: []);
        var log = new RecordingLog();
        var switcher = new FakeSwitcher();
        var models = Path.Combine(_root, "corrupt-models");
        Directory.CreateDirectory(models);
        File.WriteAllText(Path.Combine(models, "yolox_nano_person_416.onnx"), "not an onnx model");
        File.WriteAllText(Path.Combine(models, "rtmpose_m_256x192.onnx"), "not an onnx model");

        await using var session = OperatorSession.Start(
            startup,
            log,
            clock: new FakeClock(),
            appVersion: "test",
            ports: new OperatorSessionTestPorts(
                CreateSwitcher: () => switcher,
                NdiRuntimeOptions: new NdiRuntimeOptions(SearchDirectories: []),
                ModelsDirectory: models));

        var availability = await session.Perception!.Warmup.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PerceptionStatus.ModelCorrupt, availability.Status);
        Assert.Equal(PerceptionStatus.ModelCorrupt, session.Perception.Availability.Status);
        Assert.False(availability.IsReady);
        Assert.StartsWith(PerceptionAvailability.UnavailablePrefix, availability.Message);
        Assert.Contains(log.Events, entry => entry.EventName == "perception.unavailable");
        Assert.Single(session.Screen.Sources);
    }
}
