using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Tests;

public class AppBootstrapTests
{
    [Fact]
    public void The_default_config_is_loaded_from_the_data_root()
    {
        using var fixture = new ConfigFixture();
        var paths = AppPathsFor(fixture, out var programData, out var localAppData);
        CopyFixtureToDataRoot(fixture, paths);
        var probed = new List<string>();

        var startup = AppBootstrap.Load([], paths, probed.Add);

        Assert.Equal([paths.DataRoot], probed);
        Assert.False(startup.UsedConfigOverride);
        Assert.Equal(paths.ConfigFile, startup.ConfigPath);
        Assert.True(startup.IsValid, string.Join(Environment.NewLine, startup.AllErrors));

        Directory.Delete(programData, recursive: true);
        Directory.Delete(localAppData, recursive: true);
    }

    [Fact]
    public void Config_override_reaches_the_loader_and_skips_the_program_data_probe()
    {
        using var fixture = new ConfigFixture();
        var paths = AppPaths.Resolve(
            programData: Path.Combine(fixture.Root, "program-data"),
            localAppData: Path.Combine(fixture.Root, "local-app-data"));

        var startup = AppBootstrap.Load(
            ["--config", fixture.ConfigPath],
            paths,
            _ => throw new InvalidOperationException("the default data root must not be probed when --config is used"));

        Assert.True(startup.UsedConfigOverride);
        Assert.Equal(fixture.ConfigPath, startup.ConfigPath);
        Assert.True(startup.IsValid, string.Join(Environment.NewLine, startup.AllErrors));
        Assert.Equal("cam-1", startup.Config!.Config!.Cameras[0].Id);
    }

    [Fact]
    public void An_unwritable_data_root_fails_with_the_path_and_the_fix()
    {
        using var fixture = new ConfigFixture();
        var paths = AppPaths.Resolve(
            programData: Path.Combine(fixture.Root, "program-data"),
            localAppData: Path.Combine(fixture.Root, "local-app-data"));

        var startup = AppBootstrap.Load(
            [],
            paths,
            _ => throw new UnauthorizedAccessException("access is denied"));

        Assert.False(startup.IsValid);
        var error = Assert.Single(startup.AllErrors, e => e.Code == ConfigErrorCodes.DataRootNotWritable);
        Assert.Contains(paths.DataRoot, error.Message);
        Assert.Contains("--config", error.Message);
        Assert.Contains("write access", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_bad_command_line_is_reported_before_any_config_is_read()
    {
        using var fixture = new ConfigFixture();
        var paths = AppPaths.Resolve(
            programData: Path.Combine(fixture.Root, "program-data"),
            localAppData: Path.Combine(fixture.Root, "local-app-data"));
        var probed = false;

        var startup = AppBootstrap.Load(["--config"], paths, _ => probed = true);

        Assert.False(startup.IsValid);
        Assert.False(probed);
        Assert.Contains(startup.AllErrors, e => e.Code == ConfigErrorCodes.CliConfigMissingValue);
    }

    private static AppPaths AppPathsFor(ConfigFixture fixture, out string programData, out string localAppData)
    {
        programData = Path.Combine(fixture.Root, "program-data");
        localAppData = Path.Combine(fixture.Root, "local-app-data");
        return AppPaths.Resolve(programData, localAppData);
    }

    private static void CopyFixtureToDataRoot(ConfigFixture fixture, AppPaths paths)
    {
        Directory.CreateDirectory(Path.Combine(paths.DataRoot, "calibration"));
        File.Copy(fixture.ConfigPath, paths.ConfigFile);
        File.Copy(
            fixture.CalibrationPath,
            Path.Combine(paths.DataRoot, "calibration", "cameras.json"));
    }
}
