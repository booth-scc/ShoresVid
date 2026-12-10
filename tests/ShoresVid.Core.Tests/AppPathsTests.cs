using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Tests;

public class AppPathsTests
{
    [Fact]
    public void Resolves_the_config_and_log_paths_under_the_windows_special_folders()
    {
        var paths = AppPaths.Resolve(
            programData: @"C:\ProgramData",
            localAppData: @"C:\Users\booth\AppData\Local");

        Assert.Equal(@"C:\ProgramData\ShoresVid", paths.DataRoot);
        Assert.Equal(@"C:\ProgramData\ShoresVid\config.json", paths.ConfigFile);
        Assert.Equal(@"C:\Users\booth\AppData\Local\ShoresVid\logs", paths.LogDirectory);
    }

    [Fact]
    public void The_current_machine_uses_program_data_and_local_app_data()
    {
        var paths = AppPaths.ForCurrentMachine();
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.Equal(Path.Combine(programData, "ShoresVid"), paths.DataRoot);
        Assert.Equal(Path.Combine(programData, "ShoresVid", "config.json"), paths.ConfigFile);
        Assert.Equal(Path.Combine(localAppData, "ShoresVid", "logs"), paths.LogDirectory);
    }
}
