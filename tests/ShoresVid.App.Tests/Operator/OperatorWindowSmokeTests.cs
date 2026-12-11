using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using ShoresVid.App.Operator;
using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The launch smoke test: the production window builds, lays out and closes without a camera, an
/// ATEM or an NDI runtime. It does not prove anything about the screen's legibility; that is #8's
/// volunteer protocol.
/// </summary>
public class OperatorWindowSmokeTests
{
    [Fact]
    public void The_window_builds_and_closes_with_an_unavailable_config()
    {
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .SetupWithoutStarting();

        var failed = ScreenFactory.Create(
            errors:
            [
                new ConfigError(
                    ConfigErrorCodes.FileMissing,
                    @"The config file 'C:\missing.json' does not exist."),
            ],
            noConfig: true);

        var errorWindow = new MainWindow(failed, kiosk: false, monitor: null, log: null);
        errorWindow.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(errorWindow.Content);
        Assert.Equal(FailureKind.ConfigError, failed.Banner!.Kind);
        errorWindow.Close();

        var switcher = new FakeSwitcher();
        switcher.Stable(1, 3);
        var screen = ScreenFactory.Create(
            switcher,
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews());

        var window = new MainWindow(screen, kiosk: false, monitor: null, log: null);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(4, screen.Sources.Count);
        Assert.NotNull(window.Content);

        window.Close();
    }
}
