using System.Text.Json;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Operator;

/// <summary>
/// The real modules the session wires into the Follow runtime. Passed to the test seam so an app
/// test can assert the composition without opening a camera, ATEM, NDI source or model.
/// </summary>
internal sealed record OperatorSessionFollowWiring(
    ISwitcherState Switcher,
    CameraCommandService Commands,
    CameraSafetySupervisor Safety,
    IPerceptionPort Perception,
    PreviewEngine Previews,
    CalibrationSet? Calibration);

/// <summary>
/// Test seam for <see cref="OperatorSession.Start"/>: lets the app tests drive the real
/// composition without a real ATEM connection or NDI runtime. Production leaves it null.
/// </summary>
internal sealed record OperatorSessionTestPorts(
    Func<ISwitcherState>? CreateSwitcher = null,
    NdiRuntimeOptions? NdiRuntimeOptions = null,
    string? ModelsDirectory = null,
    Func<OperatorSessionFollowWiring, IFollowRuntime>? CreateFollowRuntime = null);

/// <summary>
/// Wires the running app to the Core ports: the ATEM reader, the guarded camera service and the
/// NDI preview engine. A config error starts no port at all — the screen opens on the error and
/// nothing can be actuated. The session owns shutdown, but only reports whether the NDI runtime
/// requires the process exit; Program performs it after the log flush.
/// </summary>
public sealed class OperatorSession : IAsyncDisposable
{
    private static readonly TimeSpan PreviewRetryInterval = TimeSpan.FromSeconds(5);

    private readonly AtemSwitcher? _switcher;
    private readonly CameraCommandService? _commands;
    private readonly CameraSafetySupervisor? _safety;
    private readonly PreviewEngine? _previews;
    private readonly PerceptionEngine? _perception;
    private readonly IFollowRuntime? _follow;
    private readonly IReadOnlyDictionary<string, IPreviewSource> _previewSources;
    private readonly CancellationTokenSource _previewLoopStop = new();
    private Task? _previewLoop;
    private bool _disposed;

    private OperatorSession(
        OperatorScreenViewModel screen,
        AtemSwitcher? switcher,
        CameraCommandService? commands,
        CameraSafetySupervisor? safety,
        PreviewEngine? previews,
        IReadOnlyDictionary<string, IPreviewSource> previewSources,
        PerceptionEngine? perception = null,
        IFollowRuntime? follow = null)
    {
        Screen = screen;
        _switcher = switcher;
        _commands = commands;
        _safety = safety;
        _previews = previews;
        _previewSources = previewSources;
        _perception = perception;
        _follow = follow;
    }

    public OperatorScreenViewModel Screen { get; }

    /// <summary>The Follow runtime the screen drives; exposed internally to application tests.</summary>
    internal IFollowRuntime? Follow => _follow;

    /// <summary>Perception pre-warmed at session start; the Follow runtime consumes it.</summary>
    internal IPerceptionPort? Perception => _perception;

    /// <summary>
    /// The NDI teardown's report, available after <see cref="DisposeAsync"/>. The window must not
    /// exit the process itself: Program reads this after safety stops and the log flush, then calls
    /// <c>Environment.Exit</c> once. Null until disposal has run.
    /// </summary>
    public ShutdownReport? PreviewShutdownReport { get; private set; }

    public static OperatorSession Start(
        AppStartup startup,
        IAppLog log,
        TimeProvider? clock = null,
        string? appVersion = null) =>
        Start(startup, log, clock, appVersion, ports: null);

    internal static OperatorSession Start(
        AppStartup startup,
        IAppLog log,
        TimeProvider? clock,
        string? appVersion,
        OperatorSessionTestPorts? ports)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(log);

        if (startup.Config?.Config is not { } config || !startup.IsValid)
        {
            var failed = new OperatorScreenViewModel(
                startup.ConfigPath,
                config: null,
                startup.AllErrors,
                new DisconnectedSwitcher(),
                commands: null,
                previews: null,
                previewsUnavailable: null,
                clock,
                appVersion);
            return new OperatorSession(failed, null, null, null, null, new Dictionary<string, IPreviewSource>());
        }

        AtemSwitcher? switcherLifetime = null;
        ISwitcherState switcher;
        if (ports?.CreateSwitcher is { } createSwitcher)
        {
            switcher = createSwitcher();
        }
        else
        {
            var atem = new AtemSwitcher(AtemSwitcherOptions.FromConfig(config.Switcher), log);
            atem.Start();
            switcherLifetime = atem;
            switcher = atem;
        }

        CalibrationSet? calibration = null;
        if (startup.Config.CalibrationPath is { } calibrationPath)
        {
            calibration = LoadCalibration(calibrationPath, log);
        }

        var commands = new CameraCommandService(switcher, config, log, calibration: calibration);
        var safety = new CameraSafetySupervisor(commands, switcher, log, clock);
        var previews = PreviewEngine.Open(config.Cameras, config.Previews, log, ports?.NdiRuntimeOptions);
        // Pre-warm ONNX perception off the UI thread during startup. Missing models or an
        // unusable runtime are a named availability state; the rest of the session still opens.
        var perception = PerceptionEngine.Open(log, ports?.ModelsDirectory);

        var sources = new Dictionary<string, IPreviewSource>(StringComparer.Ordinal);
        foreach (var camera in config.Cameras)
        {
            try
            {
                sources[camera.Id] = previews.CreateSource(camera.Id);
            }
            catch (ArgumentException)
            {
                // The engine validates against the same config; this cannot happen, but a missing
                // receiver must not stop the screen from starting.
                log.Warning(
                    "previews.source.missing",
                    "No preview receiver was created for a configured camera",
                    ("camera", camera.Id));
            }
        }

        IFollowRuntime follow;
        if (ports?.CreateFollowRuntime is { } createFollow)
        {
            follow = createFollow(new OperatorSessionFollowWiring(
                switcher,
                commands,
                safety,
                perception,
                previews,
                calibration));
        }
        else
        {
            follow = new FollowRuntime(
                config.Cameras,
                config.Shots,
                switcher,
                commands,
                perception,
                cameraId => previews.FrameTap(cameraId),
                calibration,
                log,
                clock);
        }

        var screen = new OperatorScreenViewModel(
            startup.ConfigPath,
            config,
            startup.AllErrors,
            switcher,
            new GuardedCameraCommands(commands),
            sources,
            previews.Availability.IsAvailable ? null : previews.Availability.Message,
            clock,
            appVersion,
            new GuardedSafetyStops(safety),
            new ConfigShotWriter(),
            log,
            follow);

        var session = new OperatorSession(
            screen, switcherLifetime, commands, safety, previews, sources, perception, follow);
        session.StartPreviewLoop(log);
        return session;
    }

    /// <summary>The session's guard-backed command service; exposed internally to application tests.</summary>
    internal CameraCommandService? Commands => _commands;

    public void Refresh() => Screen.Refresh();

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _previewLoopStop.Cancel();
        if (_previewLoop is not null)
        {
            try
            {
                await _previewLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Stop and dispose every Follow loop before the safety supervisor's Quit stop, so the
        // single 2 s shutdown budget covers every Camera and no Follow tick can race the teardown.
        if (_follow is not null)
        {
            await _follow.DisposeAsync().ConfigureAwait(false);
        }

        Screen.Dispose();

        if (_safety is not null)
        {
            await _safety.DisposeAsync().ConfigureAwait(false);
        }

        if (_switcher is not null)
        {
            await _switcher.StopAsync().ConfigureAwait(false);
        }

        if (_commands is not null)
        {
            await _commands.DisposeAsync().ConfigureAwait(false);
        }

        _perception?.Dispose();

        if (_previews is not null)
        {
            // Report only. Program performs the one process exit after this method, the safety
            // stops above and the log flush, so the log is complete before the process ends.
            PreviewShutdownReport = _previews.Shutdown();
        }

        _previewLoopStop.Dispose();
    }

    private static CalibrationSet? LoadCalibration(string path, IAppLog log)
    {
        string reason;
        try
        {
            var loaded = CalibrationSet.Load(path);
            if (loaded.Source != CalibrationSource.MissingFile)
            {
                return loaded;
            }

            reason = "calibration file does not exist";
        }
        catch (JsonException exception)
        {
            reason = $"not valid JSON: {exception.Message}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            reason = $"could not be read: {exception.Message}";
        }

        log.Warning(
            "calibration.load.failed",
            $"The calibration file '{path}' could not be loaded for guarded Follow travel checks: {reason}",
            ("path", path),
            ("reason", reason));
        return null;
    }

    private void StartPreviewLoop(IAppLog log)
    {
        _previewLoop = Task.Run(async () =>
        {
            var token = _previewLoopStop.Token;
            while (!token.IsCancellationRequested)
            {
                RefreshPreviewSources(log);
                try
                {
                    await Task.Delay(PreviewRetryInterval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        });
    }

    private void RefreshPreviewSources(IAppLog log)
    {
        var engine = _previews;
        if (engine is null)
        {
            return;
        }

        try
        {
            engine.RefreshSources();
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (Exception exception)
        {
            log.Warning(
                "previews.discovery.loop-failed",
                "NDI discovery refresh failed; the screen keeps its placeholders",
                ("exception", exception.Message));
        }

        foreach (var source in _previewSources.Values)
        {
            if (source.State is not (PreviewSourceState.Unavailable or PreviewSourceState.Stopped or PreviewSourceState.Faulted))
            {
                continue;
            }

            try
            {
                source.Start();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception exception)
            {
                log.Warning(
                    "previews.source.start-failed",
                    "A preview receiver could not be restarted",
                    ("camera", source.CameraId),
                    ("exception", exception.Message));
            }
        }
    }

    private sealed class DisconnectedSwitcher : ISwitcherState
    {
        public SwitcherSnapshot Current { get; } = new(
            SwitcherConnection.Disconnected,
            SwitcherPhase.Unknown,
            Live: null,
            Next: null,
            LiveInputs: [],
            LastKnown: null,
            UpdatedAt: null,
            Age: null);

        public event EventHandler<SwitcherSnapshot>? Changed
        {
            add { }
            remove { }
        }
    }
}
