using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// The engine is what the screen holds. Its unavailable path must be a state, not an exception,
/// because the acceptance case is a machine with no NDI at all: the app opens, the tiles say why,
/// and closing still goes through the logged teardown.
/// </summary>
public class PreviewEngineTests
{
    private static readonly CameraConfig[] Cameras =
    [
        new("cam-1", "Cam-1", "BirdDog X4 Ultra", "192.168.10.183", CameraKind.Ptz, 1, "CAM-1"),
    ];

    [Fact]
    public void A_machine_without_the_runtime_still_opens_and_reports_the_actionable_message()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();

        using var engine = OpenWithoutRuntime(directory, log);

        Assert.False(engine.Availability.IsAvailable);
        Assert.Equal(NdiRuntimeStatus.RuntimeNotFound, engine.Availability.Status);
        Assert.StartsWith("Preview unavailable — NDI runtime not found", engine.Availability.Message);
        Assert.Empty(engine.SourceBindings);
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.runtime.unavailable");
        Assert.Contains(log.Events, entry => entry.EventName == "previews.opened");
    }

    [Fact]
    public void A_source_created_without_a_runtime_starts_unavailable_with_the_same_message()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();
        using var engine = OpenWithoutRuntime(directory, log);

        using var source = engine.CreateSource("cam-1");

        Assert.False(source.Start());
        Assert.Equal(PreviewSourceState.Unavailable, source.State);
        Assert.Contains("NDI runtime not found", source.LastError);
        Assert.Null(source.TryReceive(TimeSpan.Zero));
        Assert.Equal(0, source.DroppedFrames);
    }

    [Fact]
    public void One_receiver_is_created_per_camera()
    {
        using var directory = new TempDirectory();
        using var engine = OpenWithoutRuntime(directory, new RecordingLog());

        var first = engine.CreateSource("cam-1");
        var second = engine.CreateSource("cam-1");

        Assert.Same(first, second);
    }

    [Fact]
    public void An_unknown_camera_id_is_named_in_the_exception()
    {
        using var directory = new TempDirectory();
        using var engine = OpenWithoutRuntime(directory, new RecordingLog());

        var error = Assert.Throws<ArgumentException>(() => engine.CreateSource("cam-9"));

        Assert.Contains("cam-9", error.Message);
    }

    [Fact]
    public void Discovery_without_a_runtime_returns_no_bindings_and_does_not_throw()
    {
        using var directory = new TempDirectory();
        using var engine = OpenWithoutRuntime(directory, new RecordingLog());

        Assert.Empty(engine.RefreshSources());
    }

    [Fact]
    public void Shutdown_without_a_runtime_is_graceful_and_needs_no_hard_exit()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();
        var engine = OpenWithoutRuntime(directory, log);

        var report = engine.Shutdown();

        Assert.False(report.RuntimeWasOpened);
        Assert.True(report.Graceful);
        Assert.False(report.TimedOut);
        Assert.False(report.HardExitRequired);
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.shutdown.begin");
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.shutdown.end");
    }

    [Fact]
    public void Shutdown_is_idempotent_so_a_watchdog_and_a_finally_see_the_same_report()
    {
        using var directory = new TempDirectory();
        using var engine = OpenWithoutRuntime(directory, new RecordingLog());

        Assert.Same(engine.Shutdown(), engine.Shutdown());
    }

    [Fact]
    public void A_teardown_that_returns_inside_the_wait_needs_no_hard_exit()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();
        using var engine = OpenWithoutRuntime(directory, log);
        engine.TeardownProbe = () => { };

        var report = engine.Shutdown(TimeSpan.FromSeconds(1));

        Assert.True(report.Graceful);
        Assert.False(report.TimedOut);
        Assert.False(report.HardExitRequired);
        Assert.DoesNotContain(
            log.Events,
            entry => entry.EventName == "ndi.shutdown.hard-exit-required");
    }

    [Fact]
    public void A_teardown_that_times_out_requests_the_documented_hard_exit()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();
        using var engine = OpenWithoutRuntime(directory, log);
        using var gate = new ManualResetEventSlim(false);
        engine.TeardownProbe = () => gate.Wait(TimeSpan.FromSeconds(5));

        var report = engine.Shutdown(TimeSpan.FromMilliseconds(50));

        Assert.False(report.Graceful);
        Assert.True(report.TimedOut);
        Assert.True(report.HardExitRequired);
        Assert.Contains(
            log.Events,
            entry => entry.EventName == "ndi.shutdown.hard-exit-required");

        gate.Set();
    }

    [Fact]
    public void Hard_exit_is_logged_and_delegated_to_the_process_seam()
    {
        using var directory = new TempDirectory();
        var log = new RecordingLog();
        using var engine = OpenWithoutRuntime(directory, log);
        var exit = new RecordingExit();

        engine.Shutdown();
        engine.HardExit(exit);

        Assert.True(exit.Called);
        Assert.Equal(0, exit.ExitCode);
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.shutdown.hard-exit");
    }

    [Fact]
    public void Hard_exit_before_shutdown_is_a_caller_error()
    {
        using var directory = new TempDirectory();
        using var engine = OpenWithoutRuntime(directory, new RecordingLog());

        Assert.Throws<InvalidOperationException>(() => engine.HardExit(new RecordingExit()));
    }

    [Fact]
    public void Bandwidth_from_the_config_is_passed_to_the_preview()
    {
        using var directory = new TempDirectory();
        using var engine = PreviewEngine.Open(
            Cameras,
            new PreviewsConfig(100),
            new RecordingLog(),
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]));

        Assert.Equal(100, engine.Bandwidth);
    }

    private static PreviewEngine OpenWithoutRuntime(TempDirectory directory, RecordingLog log) =>
        PreviewEngine.Open(
            Cameras,
            new PreviewsConfig(0),
            log,
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]));

    private sealed class RecordingExit : IProcessExit
    {
        public bool Called { get; private set; }

        public int ExitCode { get; private set; }

        public void Exit(int exitCode)
        {
            Called = true;
            ExitCode = exitCode;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ShoresVid.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp directory is not worth failing a test over.
            }
        }
    }
}
