using System.Diagnostics;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;
using Xunit.Abstractions;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// The lifecycle test against the runtime actually installed on the build machine. It is skipped,
/// with the searched paths in the reason, when the DLL is not there. No source is expected: this
/// proves the canary, discovery and teardown, not a live picture.
/// </summary>
public class NdiRuntimeIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public NdiRuntimeIntegrationTests(ITestOutputHelper output) => _output = output;

    [NdiRuntimeFact]
    public void The_installed_runtime_initialises_finds_and_shuts_down_without_hanging()
    {
        var log = new RecordingLog();

        var result = NdiRuntime.TryOpen(new NdiRuntimeOptions(), log);

        Assert.True(result.Info.IsAvailable, result.Info.Message);
        Assert.Equal(NdiRuntimeStatus.Ready, result.Info.Status);
        Assert.True(File.Exists(result.Info.RuntimePath));
        _output.WriteLine($"Runtime: {result.Info.RuntimePath}");

        var runtime = Assert.IsType<NdiRuntime>(result.Runtime);
        try
        {
            using (var finder = new NdiSourceFinder(runtime))
            {
                var sources = finder.FindSources(TimeSpan.FromMilliseconds(500));

                // Cameras may legitimately be on; the point is that discovery returned, not a count.
                Assert.NotNull(sources);
                _output.WriteLine(
                    $"Discovery returned {sources.Count} source(s): {string.Join(", ", sources)}");
            }

            var shutdown = Task.Run(runtime.Dispose);

            Assert.True(
                shutdown.Wait(TimeSpan.FromSeconds(5)),
                "NDIlib_destroy did not return within 5 s: this is the documented teardown hang.");
        }
        finally
        {
            runtime.Dispose();
        }

        Assert.Contains(log.Events, entry => entry.EventName == "ndi.runtime.opened");
    }

    [NdiRuntimeFact]
    public void After_a_real_runtime_session_shutdown_requires_the_documented_hard_exit()
    {
        var log = new RecordingLog();
        var engine = PreviewEngine.Open([], new PreviewsConfig(0), log);

        Assert.True(engine.Availability.IsAvailable, engine.Availability.Message);

        var report = engine.Shutdown(TimeSpan.FromSeconds(5));

        Assert.True(report.Graceful, string.Join("; ", report.Steps));
        Assert.False(report.TimedOut);
        Assert.True(report.HardExitRequired);
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.shutdown.hard-exit-required");

        // Deliberately not calling HardExit: it would kill the test host. The app's shutdown
        // ticket wires HardExit after this report.
        engine.Dispose();
    }

    [Fact]
    public void Opening_with_no_runtime_on_the_search_path_is_a_state_not_an_exception()
    {
        using var directory = new EmptyDirectory();
        var log = new RecordingLog();

        var result = NdiRuntime.TryOpen(
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]), log);

        Assert.Null(result.Runtime);
        Assert.Equal(NdiRuntimeStatus.RuntimeNotFound, result.Info.Status);
        Assert.StartsWith("Preview unavailable — NDI runtime not found", result.Info.Message);
        Assert.Contains(log.Events, entry => entry.EventName == "ndi.runtime.unavailable");
    }

    private sealed class EmptyDirectory : IDisposable
    {
        public EmptyDirectory()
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

/// <summary>A test double that records what the production path logged.</summary>
internal sealed class RecordingLog : ShoresVid.Core.Logging.IAppLog
{
    public List<(ShoresVid.Core.Logging.LogLevel Level, string EventName, string Message)> Events { get; } = [];

    public bool IsEnabled(ShoresVid.Core.Logging.LogLevel level) => true;

    public void Write(
        ShoresVid.Core.Logging.LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null) =>
        Events.Add((level, eventName, message));
}

/// <summary>
/// Runs the test only when the installed NDI runtime can be found. xUnit reads
/// <see cref="FactAttribute.Skip"/> at discovery, so the reason appears in the test output.
/// </summary>
internal sealed class NdiRuntimeFactAttribute : FactAttribute
{
    public NdiRuntimeFactAttribute()
    {
        if (!NdiRuntimeLocator.TryLocate(null, out _, out var searched))
        {
            Skip =
                $"{NdiRuntimeLocator.LibraryFileName} is not installed on this machine, so the NDI " +
                $"lifecycle cannot be exercised. Searched: {searched}";
        }
    }
}
