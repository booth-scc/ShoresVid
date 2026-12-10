using Avalonia;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Shell;

namespace ShoresVid.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var paths = AppPaths.ForCurrentMachine();
        var startup = AppBootstrap.Load(args, paths);
        var appVersion = GetAppVersion();
        var (log, warning) = CreateLog(startup, paths);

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

            var shell = new ShellModel(appVersion, startup, warning is null ? [] : [warning]);

            BuildAvaloniaApp(shell).StartWithClassicDesktopLifetime(args);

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
            (log as IDisposable)?.Dispose();
        }
    }

    // Also used by the Avalonia visual designer when no shell is supplied.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    public static AppBuilder BuildAvaloniaApp(ShellModel shell)
        => AppBuilder.Configure<App>(() => new App(shell))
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
