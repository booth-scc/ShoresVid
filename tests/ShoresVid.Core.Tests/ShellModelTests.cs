using ShoresVid.Core.Configuration;
using ShoresVid.Core.Shell;

namespace ShoresVid.Core.Tests;

public class ShellModelTests
{
    [Fact]
    public void A_valid_startup_lists_each_camera_with_its_kind_and_switcher_input()
    {
        using var fixture = new ConfigFixture();
        var startup = AppBootstrap.Load(["--config", fixture.ConfigPath], Paths(fixture));

        var shell = new ShellModel("0.1.0", startup);

        Assert.Equal("ShoresVid 0.1.0", shell.VersionText);
        Assert.Equal(fixture.ConfigPath, shell.ConfigPath);
        Assert.Contains(fixture.ConfigPath, shell.ConfigPathText);
        Assert.False(shell.HasConfigErrors);
        Assert.Equal(string.Empty, shell.ConfigErrorText);

        Assert.Collection(
            shell.Cameras,
            camera =>
            {
                Assert.Equal("cam-1", camera.Id);
                Assert.Contains("Cam-1", camera.Summary);
                Assert.Contains("PTZ", camera.Summary);
                Assert.Contains("switcher input 1", camera.Summary);
            },
            camera =>
            {
                Assert.Equal("cam-2s", camera.Id);
                Assert.Contains("FIXED", camera.Summary);
                Assert.Contains("switcher input 2", camera.Summary);
            },
            _ => { },
            _ => { });

        Assert.False(shell.HasNoCameras);
        Assert.Equal("state unknown — switcher not connected", shell.LiveText);
        Assert.Equal("state unknown — switcher not connected", shell.NextText);
    }

    [Fact]
    public void A_config_error_is_visible_and_named()
    {
        using var fixture = new ConfigFixture();
        File.Delete(fixture.CalibrationPath);
        var startup = AppBootstrap.Load(["--config", fixture.ConfigPath], Paths(fixture));

        var shell = new ShellModel("0.1.0", startup);

        Assert.True(shell.HasConfigErrors);
        Assert.Contains(ConfigErrorCodes.CalibrationMissing, shell.ConfigErrorText);
        Assert.Contains(fixture.CalibrationPath, shell.ConfigErrorText);
        Assert.Empty(shell.Cameras);
        Assert.True(shell.HasNoCameras);
    }

    [Fact]
    public void A_startup_warning_is_shown_next_to_the_config_state()
    {
        using var fixture = new ConfigFixture();
        var startup = AppBootstrap.Load(["--config", fixture.ConfigPath], Paths(fixture));

        var shell = new ShellModel("0.1.0", startup, ["Could not open the log file."]);

        Assert.True(shell.HasWarnings);
        Assert.Contains("Could not open the log file.", shell.WarningText);
    }

    private static AppPaths Paths(ConfigFixture fixture) =>
        AppPaths.Resolve(
            programData: Path.Combine(fixture.Root, "program-data"),
            localAppData: Path.Combine(fixture.Root, "local-app-data"));
}
