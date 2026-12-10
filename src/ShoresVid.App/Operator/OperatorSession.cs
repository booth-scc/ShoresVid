using ShoresVid.Core.Actuation;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Safety;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Operator;

/// <summary>
/// Wires the running app to the Core ports: the ATEM reader, the guarded camera service and the
/// NDI preview engine. A config error starts no port at all — the screen opens on the error and
/// nothing can be actuated. The session owns shutdown, including the NDI hard-exit fallback.
/// </summary>
public sealed class OperatorSession : IAsyncDisposable
{
    private static readonly TimeSpan PreviewRetryInterval = TimeSpan.FromSeconds(5);

    private readonly AtemSwitcher? _switcher;
    private readonly CameraCommandService? _commands;
    private readonly CameraSafetySupervisor? _safety;
    private readonly PreviewEngine? _previews;
    private readonly IReadOnlyDictionary<string, IPreviewSource> _previewSources;
    private readonly IProcessExit _exit;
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
        IProcessExit exit)
    {
        Screen = screen;
        _switcher = switcher;
        _commands = commands;
        _safety = safety;
        _previews = previews;
        _previewSources = previewSources;
        _exit = exit;
    }

    public OperatorScreenViewModel Screen { get; }

    public static OperatorSession Start(
        AppStartup startup,
        IAppLog log,
        TimeProvider? clock = null,
        IProcessExit? exit = null,
        string? appVersion = null)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(log);

        var processExit = exit ?? EnvironmentProcessExit.Instance;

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
            return new OperatorSession(failed, null, null, null, null, new Dictionary<string, IPreviewSource>(), processExit);
        }

        var switcher = new AtemSwitcher(AtemSwitcherOptions.FromConfig(config.Switcher), log);
        switcher.Start();

        var commands = new CameraCommandService(switcher, config, log);
        var safety = new CameraSafetySupervisor(commands, switcher, log, clock);
        var previews = PreviewEngine.Open(config.Cameras, config.Previews, log);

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
            new ConfigShotWriter());

        var session = new OperatorSession(screen, switcher, commands, safety, previews, sources, processExit);
        session.StartPreviewLoop(log);
        return session;
    }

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

        if (_previews is not null)
        {
            var report = _previews.Shutdown();
            if (report.HardExitRequired)
            {
                _previews.HardExit(_exit);
            }
        }

        _previewLoopStop.Dispose();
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
            OnAirInputs: [],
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
