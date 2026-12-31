using System.Diagnostics;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Perception;

/// <summary>
/// Owns pre-warmed ONNX sessions and one background worker per following Camera. The pre-warm and
/// every frame run off the UI/steering thread; steering reads <see cref="LatestObservations"/> as a
/// non-blocking snapshot. Per-Camera faults are logged and reported as no observation without
/// crashing or leaving a Camera with anything to steer by. Opening never throws for missing models
/// or an unusable runtime: the named reason is in <see cref="Availability"/>.
/// </summary>
public sealed class PerceptionEngine : IPerceptionPort
{
    private readonly PerceptionOptions _options;
    private readonly IAppLog _log;
    private readonly Func<PerceptionModelLoadResult> _loadModels;
    private readonly Func<long> _nowTicks;
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource<PerceptionAvailability> _warmup =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, CameraWorker> _activeWorkers = new(StringComparer.Ordinal);
    private readonly List<CameraWorker> _allWorkers = [];
    private readonly Dictionary<string, StoredObservations> _latest = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _faults = new(StringComparer.Ordinal);
    private readonly Thread _prewarmThread;
    private volatile PerceptionAvailability _availability = PerceptionAvailability.WarmingUp();
    private IPerceptionModelSet? _models;
    private bool _disposed;

    internal PerceptionEngine(
        PerceptionOptions options,
        IAppLog log,
        Func<PerceptionModelLoadResult> loadModels,
        Func<long>? nowTicks = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(loadModels);

        _options = options;
        _log = log;
        _loadModels = loadModels;
        _nowTicks = nowTicks ?? Stopwatch.GetTimestamp;

        _prewarmThread = new Thread(PrewarmLoop)
        {
            IsBackground = true,
            Name = "ShoresVid perception prewarm",
        };
        _prewarmThread.Start();
    }

    public static PerceptionEngine Open(IAppLog log, string? modelsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        var directory = string.IsNullOrWhiteSpace(modelsDirectory)
            ? Path.Combine(AppContext.BaseDirectory, PerceptionModelFiles.DirectoryName)
            : Path.GetFullPath(modelsDirectory);
        var options = new PerceptionOptions { ModelsDirectory = directory };
        return new PerceptionEngine(
            options,
            log,
            () => PerceptionModelLoader.Load(directory, log, options),
            Stopwatch.GetTimestamp);
    }

    public PerceptionAvailability Availability => _availability;

    public Task<PerceptionAvailability> Warmup => _warmup.Task;

    public void StartFollowing(PreviewFrameTap tap)
    {
        ArgumentNullException.ThrowIfNull(tap);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_activeWorkers.TryGetValue(tap.CameraId, out var existing))
            {
                if (!ReferenceEquals(existing.Tap, tap))
                {
                    throw new ArgumentException(
                        $"Camera '{tap.CameraId}' is already following a different frame tap.", nameof(tap));
                }

                return;
            }

            _latest.Remove(tap.CameraId);
            _faults.Remove(tap.CameraId);
            var worker = new CameraWorker(tap);
            _activeWorkers[tap.CameraId] = worker;
            _allWorkers.Add(worker);
            worker.Task = Task.Run(() => RunWorkerAsync(worker));
        }
    }

    public void StopFollowing(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        CameraWorker? worker = null;
        lock (_gate)
        {
            if (_activeWorkers.Remove(cameraId, out var active))
            {
                worker = active;
            }

            _latest.Remove(cameraId);
            _faults.Remove(cameraId);
        }

        worker?.Cancel();
    }

    public IReadOnlyList<PersonObservation>? LatestObservations(string cameraId, TimeSpan? maxAge = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        var limit = maxAge ?? _options.ObservationStaleAfter;
        if (limit < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        }

        var now = _nowTicks();
        lock (_gate)
        {
            if (!_latest.TryGetValue(cameraId, out var stored))
            {
                return null;
            }

            var ageSeconds = (double)(now - stored.ArrivalTicks) / Stopwatch.Frequency;
            if (ageSeconds > limit.TotalSeconds)
            {
                return null;
            }

            return stored.Observations;
        }
    }

    public PerceptionCameraStatus CameraStatus(string cameraId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        var now = _nowTicks();
        lock (_gate)
        {
            if (!_activeWorkers.ContainsKey(cameraId))
            {
                return new PerceptionCameraStatus(PerceptionCameraState.NotFollowing);
            }

            if (_faults.TryGetValue(cameraId, out var faultReason))
            {
                return new PerceptionCameraStatus(PerceptionCameraState.Faulted, faultReason);
            }

            if (_latest.TryGetValue(cameraId, out var stored))
            {
                var ageSeconds = (double)(now - stored.ArrivalTicks) / Stopwatch.Frequency;
                if (ageSeconds <= _options.ObservationStaleAfter.TotalSeconds)
                {
                    return new PerceptionCameraStatus(PerceptionCameraState.Fresh);
                }

                return new PerceptionCameraStatus(
                    PerceptionCameraState.Stale,
                    $"the latest observation is {Math.Round(ageSeconds * 1000.0, 1)} ms old " +
                    "(stale or missing Picture)");
            }

            return new PerceptionCameraStatus(
                PerceptionCameraState.Stale,
                "no fresh observation has arrived (stale or missing Picture)");
        }
    }

    public void Dispose()
    {
        CameraWorker[] workers;
        IPerceptionModelSet? models;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            workers = _allWorkers.ToArray();
            _activeWorkers.Clear();
            _latest.Clear();
            _faults.Clear();
        }

        foreach (var worker in workers)
        {
            worker.Cancel();
        }

        var tasks = workers
            .Where(worker => worker.Task is not null)
            .Select(worker => worker.Task!)
            .ToArray();
        if (tasks.Length > 0)
        {
            try
            {
                if (!Task.WaitAll(tasks, TimeSpan.FromSeconds(2)))
                {
                    _log.Warning(
                        "perception.dispose.timeout",
                        "Perception workers did not stop within 2 s; leaving them as background work");
                }
            }
            catch (AggregateException)
            {
                // Worker loops catch their own faults; this is belt and braces.
            }
        }

        lock (_gate)
        {
            models = _models;
            _models = null;
        }

        models?.Dispose();

        if (!_prewarmThread.Join(TimeSpan.FromMilliseconds(100)))
        {
            _log.Information(
                "perception.prewarm.still-running",
                "Perception pre-warm is still finishing on its background thread; it will dispose its sessions when done");
        }
    }

    private void PrewarmLoop()
    {
        var started = _nowTicks();
        _log.Information(
            "perception.prewarm.begin",
            "Preparing ONNX perception sessions off the UI thread",
            ("models", _options.ModelsDirectory));

        PerceptionModelLoadResult result;
        try
        {
            result = _loadModels();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var availability = PerceptionAvailability.Faulted(exception.Message);
            _log.Error(
                "perception.unavailable",
                availability.Message,
                ("status", availability.Status.ToString()),
                ("exception", exception.Message));
            result = new PerceptionModelLoadResult(null, availability);
        }

        var discarded = false;
        lock (_gate)
        {
            if (_disposed)
            {
                discarded = true;
            }
            else
            {
                _models = result.Models;
                _availability = result.Availability;
            }
        }

        if (discarded)
        {
            result.Models?.Dispose();
            _warmup.TrySetResult(result.Availability);
            return;
        }

        _warmup.TrySetResult(result.Availability);
        var elapsed = _nowTicks() - started;
        var elapsedMs = (double)elapsed / Stopwatch.Frequency * 1000.0;
        _log.Information(
            "perception.prewarm.end",
            "ONNX perception sessions pre-warm finished",
            ("status", result.Availability.Status.ToString()),
            ("provider", result.Availability.Provider is { } provider
                ? PerceptionAvailability.ProviderName(provider)
                : null),
            ("duration-ms", Math.Round(elapsedMs, 1)));
    }

    private async Task RunWorkerAsync(CameraWorker worker)
    {
        var token = worker.Cancellation.Token;
        try
        {
            var availability = await Warmup.WaitAsync(token).ConfigureAwait(false);
            if (!availability.IsReady || token.IsCancellationRequested)
            {
                return;
            }

            IPerceptionModelSet? models;
            lock (_gate)
            {
                if (_disposed || token.IsCancellationRequested)
                {
                    return;
                }

                models = _models;
            }

            if (models is null)
            {
                return;
            }

            var pipeline = new PerceptionPipeline(models, _options, _log);

            while (!token.IsCancellationRequested)
            {
                PreviewFrame? frame;
                try
                {
                    frame = await worker.Tap
                        .WaitForLatestAsync(Timeout.InfiniteTimeSpan, token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (frame is null)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    continue;
                }

                using (frame)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    ProcessFrame(worker, pipeline, frame, token);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            lock (_gate)
            {
                _latest.Remove(worker.CameraId);
                _faults[worker.CameraId] = $"perception worker stopped: {exception.Message}";
            }

            _log.Error(
                "perception.worker.failed",
                "A perception worker stopped unexpectedly",
                ("camera", worker.CameraId),
                ("exception", exception.Message));
        }
        finally
        {
            worker.Cancellation.Dispose();
        }
    }

    private void ProcessFrame(
        CameraWorker worker,
        PerceptionPipeline pipeline,
        PreviewFrame frame,
        CancellationToken token)
    {
        var now = _nowTicks();
        var frameAgeSeconds = (double)(now - frame.ArrivalTicks) / Stopwatch.Frequency;
        if (frameAgeSeconds > _options.FrameStaleAfter.TotalSeconds)
        {
            ClearLatest(worker);
            if (worker.MarkStaleLogged())
            {
                _log.Warning(
                    "perception.frame.stale",
                    "Discarded a stale Preview frame; there is no observation to steer by",
                    ("camera", worker.CameraId),
                    ("age-ms", Math.Round(frameAgeSeconds * 1000.0, 1)));
            }

            return;
        }

        worker.ClearStale();

        var started = _nowTicks();
        PerceptionFrameResult result;
        try
        {
            result = pipeline.ProcessFrame(frame);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            HandleFault(worker, exception);
            return;
        }

        var elapsed = _nowTicks() - started;
        var elapsedSeconds = (double)elapsed / Stopwatch.Frequency;
        if (elapsedSeconds > _options.SlowFrameThreshold.TotalSeconds)
        {
            ClearLatest(worker);
            _log.Warning(
                "perception.frame.slow",
                "A slow perception frame was discarded and reported as no observation",
                ("camera", worker.CameraId),
                ("elapsed-ms", Math.Round(elapsedSeconds * 1000.0, 1)),
                ("threshold-ms", _options.SlowFrameThreshold.TotalMilliseconds));
            return;
        }

        worker.ClearFault();
        lock (_gate)
        {
            _faults.Remove(worker.CameraId);
        }

        if (!result.Updated || token.IsCancellationRequested)
        {
            return;
        }

        var observations = WithAppearance(result.Observations, frame);

        lock (_gate)
        {
            if (_disposed || token.IsCancellationRequested ||
                !_activeWorkers.TryGetValue(worker.CameraId, out var current) ||
                !ReferenceEquals(current, worker))
            {
                return;
            }

            _latest[worker.CameraId] = new StoredObservations(observations, frame.ArrivalTicks);
        }
    }

    private static PersonObservation[] WithAppearance(
        IReadOnlyList<PersonObservation> observations,
        PreviewFrame frame)
    {
        var result = new PersonObservation[observations.Count];
        var pixels = frame.Pixels.Span;
        for (var i = 0; i < observations.Count; i++)
        {
            var observation = observations[i];
            var appearance = SpatialHsvHistogram.Compute(
                pixels,
                frame.Stride,
                frame.Width,
                frame.Height,
                observation.Box,
                TrackerOptions.Default);
            result[i] = appearance is null ? observation : observation with { Appearance = appearance };
        }

        return result;
    }

    private void HandleFault(CameraWorker worker, Exception exception)
    {
        var logFault = worker.MarkFaultLogged();
        lock (_gate)
        {
            _latest.Remove(worker.CameraId);
            _faults[worker.CameraId] = exception.Message;
        }

        if (logFault)
        {
            _log.Error(
                "perception.fault",
                "Perception failed on a Preview frame; no observation was produced",
                ("camera", worker.CameraId),
                ("exception", exception.GetType().Name),
                ("message", exception.Message));
        }
    }

    private void ClearLatest(CameraWorker worker)
    {
        lock (_gate)
        {
            _latest.Remove(worker.CameraId);
        }
    }

    private sealed record StoredObservations(IReadOnlyList<PersonObservation> Observations, long ArrivalTicks);

    private sealed class CameraWorker
    {
        private bool _faultLogged;
        private bool _staleLogged;

        public CameraWorker(PreviewFrameTap tap)
        {
            Tap = tap;
            CameraId = tap.CameraId;
        }

        public string CameraId { get; }
        public PreviewFrameTap Tap { get; }
        public CancellationTokenSource Cancellation { get; } = new();
        public Task? Task { get; set; }

        public void Cancel()
        {
            try
            {
                Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public bool MarkFaultLogged()
        {
            if (_faultLogged)
            {
                return false;
            }

            _faultLogged = true;
            return true;
        }

        public void ClearFault() => _faultLogged = false;

        public bool MarkStaleLogged()
        {
            if (_staleLogged)
            {
                return false;
            }

            _staleLogged = true;
            return true;
        }

        public void ClearStale() => _staleLogged = false;
    }
}
