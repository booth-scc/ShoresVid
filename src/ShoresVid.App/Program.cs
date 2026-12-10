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
            return 2;
        }

        var startup = AppBootstrap.Load(displayArguments.Remaining, paths);
        var kiosk = displayArguments.Requested || (startup.Config?.Config?.Ui.Kiosk ?? false);
        var appVersion = GetAppVersion();
        var (log, warning) = CreateLog(startup, paths);
        OperatorSession? session = null;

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

            BuildAvaloniaApp(session.Screen, kiosk, displayArguments.Monitor, log)
                .StartWithClassicDesktopLifetime([.. displayArguments.Remaining]);

            log.Information("shutdown", "ShoresVid closed");
            return 0;
        }
        catch (Exception exception)
        {
            log.Error("app.crashed", "Unhandled exception", ("exception", exception.ToString()));
            return 1;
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
            }

            (log as IDisposable)?.Dispose();
        }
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
