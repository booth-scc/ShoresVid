using System.Collections.Concurrent;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Previews;

/// <summary>
/// What happened while closing the preview module. <see cref="HardExitRequired"/> is true whenever
/// an NDI runtime session was opened, and also when the bounded teardown wait timed out. The spike
/// saw the process hang after <c>NDIlib_recv_destroy</c>/<c>NDIlib_find_destroy</c> returned
/// (research §1), so a clean teardown of a real runtime is still followed by the app's one process
/// exit, after safety stops and the log flush. A bounded teardown keeps a destroy that itself hangs
/// from blocking that shutdown.
/// </summary>
public sealed record ShutdownReport(
    bool RuntimeWasOpened,
    bool Graceful,
    bool TimedOut,
    bool HardExitRequired,
    IReadOnlyList<string> Steps);

/// <summary>
/// Owns the process's NDI runtime, discovery and the receivers the screen creates. Opening never
/// throws: without the runtime it comes back unavailable with the sentence the screen renders, and
/// every other method stays callable. Closing runs on a watchdog thread, logs each step, and tells
/// the app when the documented hard exit is required.
/// </summary>
public sealed class PreviewEngine : IDisposable
{
    public static readonly TimeSpan DefaultShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private readonly IReadOnlyList<CameraConfig> _cameras;
    private readonly List<NdiPreviewSource> _sources = [];
    private readonly Dictionary<string, NdiPreviewSource> _sourceByCamera = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PreviewFrameTap> _tapByCamera = new(StringComparer.Ordinal);
    private readonly IAppLog _log;

    private volatile NdiRuntimeInfo _availability;
    private volatile PreviewSourceDirectory? _directory;
    private volatile NdiRuntime? _runtime;
    private ShutdownReport? _report;
    private bool _disposed;

    /// <summary>
    /// Test seam for the documented hang. Runs first on the teardown thread; the real path leaves
    /// it null. It lets a test hold teardown past the wait without a native runtime.
    /// </summary>
    internal Action? TeardownProbe { get; set; }

    private PreviewEngine(IReadOnlyList<CameraConfig> cameras, int bandwidth, IAppLog log)
    {
        _cameras = cameras;
        Bandwidth = bandwidth;
        _log = log;
        _availability = NdiRuntimeInfo.RuntimeNotFound("(not searched yet)");
    }

    /// <summary>The NDI receive bandwidth from <c>previews.bandwidth</c> (0 lowest .. 100 highest).</summary>
    public int Bandwidth { get; }

    /// <summary>The global preview state; non-available carries the message the screen shows.</summary>
    public NdiRuntimeInfo Availability => _availability;

    /// <summary>The bindings from the last <see cref="RefreshSources"/>, empty before the first one.</summary>
    public IReadOnlyList<PreviewBinding> SourceBindings => _directory?.Current ?? [];

    public static PreviewEngine Open(
        IReadOnlyList<CameraConfig> cameras,
        PreviewsConfig previews,
        IAppLog log,
        NdiRuntimeOptions? runtimeOptions = null,
        DiscoveryOptions? discoveryOptions = null)
    {
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(previews);
        ArgumentNullException.ThrowIfNull(log);

        var engine = new PreviewEngine(cameras, previews.Bandwidth, log);
        var opened = NdiRuntime.TryOpen(runtimeOptions, log);
        engine._availability = opened.Info;
        engine._runtime = opened.Runtime;

        if (opened.Runtime is not null)
        {
            try
            {
                engine._directory = new PreviewSourceDirectory(
                    cameras,
                    new NdiSourceFinder(opened.Runtime),
                    discoveryOptions);
            }
            catch (Exception exception) when (exception is
                DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException)
            {
                opened.Runtime.Dispose();
                engine._runtime = null;
                engine._availability = NdiRuntimeInfo.Faulted(
                    $"the NDI runtime opened but discovery could not start: {exception.Message}");
                log.Error(
                    "previews.discovery.failed",
                    engine._availability.Message,
                    ("exception", exception.Message));
            }
        }

        log.Information(
            "previews.opened",
            "Preview module opened",
            ("available", engine._availability.IsAvailable),
            ("cameras", cameras.Count),
            ("bandwidth", previews.Bandwidth),
            ("message", engine._availability.Message));

        return engine;
    }

    /// <summary>
    /// Ask discovery again and update every Camera's binding. A name that was missing and comes
    /// back is ready on the next call. Call this off the UI thread: it can wait for discovery.
    /// </summary>
    public IReadOnlyList<PreviewBinding> RefreshSources()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var directory = _directory;
            if (directory is null)
            {
                return [];
            }

            try
            {
                var bindings = directory.Refresh();
                _log.Information(
                    "previews.discovery",
                    "NDI discovery refreshed",
                    ("found", bindings.Count(binding => binding.IsReady)),
                    ("cameras", bindings.Count));

                foreach (var binding in bindings.Where(binding => !binding.IsReady))
                {
                    _log.Warning(
                        "previews.discovery.unresolved",
                        binding.Message,
                        ("camera", binding.CameraId),
                        ("state", binding.State.ToString()),
                        ("source", binding.NdiName));
                }

                return bindings;
            }
            catch (Exception exception) when (exception is
                DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _availability = NdiRuntimeInfo.Faulted(
                    $"NDI discovery failed: {exception.Message}. Restart ShoresVid; if it persists, " +
                    "reinstall NDI Tools 6 from https://ndi.video/tools/.");
                _log.Error(
                    "previews.discovery.failed",
                    _availability.Message,
                    ("exception", exception.Message));
                return [];
            }
        }
    }

    /// <summary>
    /// Create the receiver for one Camera. The returned source is not connected until
    /// <see cref="IPreviewSource.Start"/>; without a runtime or a ready binding that call returns
    /// false and the source explains why.
    /// </summary>
    public IPreviewSource CreateSource(string cameraId)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var camera = _cameras.FirstOrDefault(
                candidate => string.Equals(candidate.Id, cameraId, StringComparison.Ordinal))
                ?? throw new ArgumentException(
                    $"No Camera with id '{cameraId}' is configured.", nameof(cameraId));

            // One receiver per Camera: a second tile for the same Camera shares the first source,
            // so two tiles cannot open two receivers for one name.
            if (_sourceByCamera.TryGetValue(camera.Id, out var existing) && !existing.IsDisposed)
            {
                return existing;
            }

            var tap = TapForCamera(camera);
            var source = new NdiPreviewSource(
                camera.Id,
                camera.Name,
                camera.NdiName,
                Bandwidth,
                _runtime,
                () => Preflight(camera.Id),
                _log,
                tap);
            _sourceByCamera[camera.Id] = source;
            _sources.Add(source);
            return source;
        }
    }

    /// <summary>
    /// The bounded latest-frame tap for one Camera. It is fed by that Camera's existing single
    /// receiver; asking for the tap never creates a receiver, and asking twice returns the same tap.
    /// </summary>
    public PreviewFrameTap FrameTap(string cameraId)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var camera = _cameras.FirstOrDefault(
                candidate => string.Equals(candidate.Id, cameraId, StringComparison.Ordinal))
                ?? throw new ArgumentException(
                    $"No Camera with id '{cameraId}' is configured.", nameof(cameraId));

            return TapForCamera(camera);
        }
    }

    private PreviewFrameTap TapForCamera(CameraConfig camera)
    {
        if (!_tapByCamera.TryGetValue(camera.Id, out var tap))
        {
            tap = new PreviewFrameTap(camera.Id);
            _tapByCamera[camera.Id] = tap;
        }

        return tap;
    }

    /// <summary>
    /// Stop every receiver, destroy discovery and the runtime, then report what happened. Runs the
    /// native teardown on its own background thread and waits only for the bounded timeout, so a
    /// destroy that hangs cannot block shutdown. A report from a session that opened the runtime
    /// asks for the process exit, even when every teardown call returned; a timeout asks too.
    /// </summary>
    public ShutdownReport Shutdown(TimeSpan? timeout = null)
    {
        lock (_gate)
        {
            if (_report is not null)
            {
                return _report;
            }

            _disposed = true;

            var limit = timeout is { } requested && requested > TimeSpan.Zero
                ? requested
                : DefaultShutdownTimeout;
            var sources = _sources.ToArray();
            var directory = _directory;
            var runtime = _runtime;
            var runtimeWasOpened = runtime is not null;

            _log.Information(
                "ndi.shutdown.begin",
                "Stopping NDI previews",
                ("sources", sources.Length),
                ("runtime-open", runtimeWasOpened));

            var steps = new ConcurrentQueue<string>();
            Exception? error = null;

            var teardown = new Thread(() =>
            {
                try
                {
                    TeardownProbe?.Invoke();

                    foreach (var source in sources)
                    {
                        source.Dispose();
                    }

                    steps.Enqueue($"stopped {sources.Length} preview receiver(s)");

                    if (directory is not null)
                    {
                        directory.Dispose();
                        steps.Enqueue("destroyed NDI discovery");
                    }

                    if (runtime is not null)
                    {
                        runtime.Dispose();
                        steps.Enqueue("destroyed the NDI runtime");
                    }
                }
                catch (Exception exception)
                {
                    error = exception;
                }
            })
            {
                IsBackground = true,
                Name = "ShoresVid NDI teardown",
            };

            teardown.Start();
            var joined = teardown.Join(limit);
            if (!joined)
            {
                steps.Enqueue($"teardown did not finish within {limit.TotalSeconds:F1} s");
            }
            else if (error is not null)
            {
                steps.Enqueue($"teardown failed: {error.Message}");
            }

            if (!runtimeWasOpened)
            {
                steps.Enqueue("no NDI runtime was opened");
            }

            _directory = null;
            _runtime = null;
            _sources.Clear();

            foreach (var tap in _tapByCamera.Values)
            {
                tap.Dispose();
            }

            _tapByCamera.Clear();

            var graceful = joined && error is null;
            var timedOut = !joined;

            // The known hang happens after the destroy calls return, so opening a runtime session
            // is enough to require the process exit; a timeout requires it even without one.
            var hardExitRequired = runtimeWasOpened || timedOut;
            var report = new ShutdownReport(
                runtimeWasOpened,
                graceful,
                timedOut,
                hardExitRequired,
                steps.ToArray());
            _report = report;

            _log.Information(
                "ndi.shutdown.end",
                "NDI teardown finished",
                ("graceful", graceful),
                ("timed-out", timedOut),
                ("hard-exit-required", hardExitRequired),
                ("steps", string.Join("; ", report.Steps)));

            if (hardExitRequired)
            {
                _log.Information(
                    "ndi.shutdown.hard-exit-required",
                    "The NDI runtime leaves the process unable to exit after teardown returned; " +
                    "the app must exit the process once safety stops and the log are flushed.",
                    ("timed-out", timedOut),
                    ("runtime-opened", runtimeWasOpened));
            }

            return report;
        }
    }

    /// <summary>
    /// Log and terminate through the process seam. Kept for callers that have not moved to the
    /// app's post-shutdown exit; production calls <see cref="EnvironmentProcessExit"/> from
    /// Program after the log flush, not from this module.
    /// </summary>
    public void HardExit(IProcessExit exit)
    {
        ArgumentNullException.ThrowIfNull(exit);

        ShutdownReport report;
        lock (_gate)
        {
            report = _report
                ?? throw new InvalidOperationException("Call Shutdown before HardExit.");
        }

        _log.Information(
            "ndi.shutdown.hard-exit",
            "Exiting the process after NDI teardown",
            ("hard-exit-required", report.HardExitRequired),
            ("timed-out", report.TimedOut));
        exit.Exit(0);
    }

    public void Dispose() => Shutdown();

    private string? Preflight(string cameraId)
    {
        // No engine lock here: sources may call Start while Shutdown holds the engine lock and
        // waits for that source's lock. The fields read are immutable or swapped atomically.
        var runtime = _runtime;
        if (runtime is null)
        {
            return _availability.Message;
        }

        if (runtime.IsDisposed)
        {
            return "Preview unavailable — the NDI runtime has been shut down.";
        }

        var directory = _directory;
        if (directory is null)
        {
            return _availability.Message;
        }

        var binding = directory.Current.FirstOrDefault(
            candidate => string.Equals(candidate.CameraId, cameraId, StringComparison.Ordinal));

        if (binding is null)
        {
            return $"{cameraId}: NDI discovery has not run yet. Refresh preview sources before " +
                   "starting this Preview.";
        }

        return binding.IsReady ? null : binding.Message;
    }
}
