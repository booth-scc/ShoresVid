using Avalonia;
using ShoresVid.App.Operator;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;

namespace ShoresVid.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var paths = AppPaths.ForCurrentMachine();
        var displayArguments = KioskCommandLine.Parse(args);

        if (displayArguments.Error is { } displayError)
        {
            // This runs before logging exists, so the failure is the nonzero exit and stderr.
            Console.Error.WriteLine($"ShoresVid: {displayError}");
            return AppShutdown.InvalidMonitorExitCode;
        }

        var startup = AppBootstrap.Load(displayArguments.Remaining, paths);
        var kiosk = displayArguments.Requested || (startup.Config?.Config?.Ui.Kiosk ?? false);
        var appVersion = GetAppVersion();
        var (log, warning) = CreateLog(startup, paths);
        OperatorSession? session = null;
        var exitCode = 0;

        try
        {
            StartupFacts.FromCurrentProcess(appVersion, startup.ConfigPath).Write(log);

            foreach (var error in startup.AllErrors)
            {
                log.Error("config.invalid", error.Message, ("code", error.Code));
            }

            if (startup.Config?.Config is { } config)
            {
                log.Information(
                    "config.loaded",
                    "Config loaded",
                    ("config-path", startup.ConfigPath),
                    ("cameras", config.Cameras.Count),
                    ("shots", config.Shots.Count),
                    ("kiosk", config.Ui.Kiosk));
            }

            if (kiosk)
            {
                log.Information(
                    "kiosk.enabled",
                    "Kiosk mode: full screen with no window chrome",
                    ("exit-gesture", KioskExit.GestureText),
                    ("monitor", displayArguments.Monitor));
            }

            session = OperatorSession.Start(startup, log, appVersion: appVersion);
            if (warning is not null)
            {
                log.Warning("startup.warning", warning);
            }

            // The lifetime's code is the app's result: an invalid --monitor requests shutdown with
            // 2 from the window, and that must reach the process exit rather than be replaced by 0.
            exitCode = BuildAvaloniaApp(session.Screen, kiosk, displayArguments.Monitor, log)
                .StartWithClassicDesktopLifetime([.. displayArguments.Remaining]);

            log.Information("shutdown", "ShoresVid closed", ("exit-code", exitCode));
        }
        catch (Exception exception)
        {
            log.Error("app.crashed", "Unhandled exception", ("exception", exception.ToString()));
            exitCode = 1;
        }
        finally
        {
            try
            {
                session?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                log.Error(
                    "shutdown.failed",
                    "Shutting down the operator session failed",
                    ("exception", exception.ToString()));
                exitCode = 1;
            }

            // An NDI runtime session is known to leave this process unable to exit once it has
            // been opened, even when NDIlib_destroy returned (research §1). Say so while the log
            // still exists, flush it, and only then leave; safety stops and the session shutdown
            // above have already run.
            var report = session?.PreviewShutdownReport;
            if (report?.HardExitRequired == true)
            {
                log.Information(
                    "ndi.shutdown.hard-exit",
                    "Exiting the process after NDI teardown and safety stops; the log is flushed first",
                    ("timed-out", report.TimedOut));
            }

            (log as IDisposable)?.Dispose();
        }

        if (session?.PreviewShutdownReport?.HardExitRequired == true)
        {
            Environment.Exit(exitCode);
        }

        return exitCode;
    }

    // Also used by the Avalonia visual designer when no screen is supplied.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static AppBuilder BuildAvaloniaApp(
        OperatorScreenViewModel screen,
        bool kiosk,
        int? monitor,
        IAppLog? log)
        => AppBuilder.Configure<App>(() => new App(screen, kiosk, monitor, log))
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static (IAppLog Log, string? Warning) CreateLog(AppStartup startup, AppPaths paths)
    {
        var level = startup.Config?.Config?.Logging.Level ?? LogLevel.Information;

        try
        {
#if DEBUG
            return (
                new MultiLog(new RollingFileLog(paths.LogDirectory, level), new ConsoleLog(level)),
                null);
#else
            return (new RollingFileLog(paths.LogDirectory, level), null);
#endif
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            var warning =
                $"Logging is degraded: could not open '{paths.LogDirectory}': {exception.Message}. " +
                "No log file will be written.";
            return (new ConsoleLog(level), warning);
        }
    }

    private static string GetAppVersion()
    {
        var version = typeof(Program).Assembly.GetName().Version;
        return version is null ? "unknown" : version.ToString(3);
    }
}
