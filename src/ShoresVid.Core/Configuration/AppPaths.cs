namespace ShoresVid.Core.Configuration;

/// <summary>
/// The two machine-wide folders the app uses. Config and future shared state live under
/// <c>%ProgramData%\ShoresVid</c>; logs live under <c>%LocalAppData%\ShoresVid\logs</c>.
/// </summary>
public sealed record AppPaths(string DataRoot, string ConfigFile, string LogDirectory)
{
    /// <summary>Resolve the paths from explicit folder roots (tests and unusual hosts).</summary>
    public static AppPaths Resolve(string programData, string localAppData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programData);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);

        var dataRoot = Path.Combine(programData, "ShoresVid");
        return new AppPaths(
            DataRoot: dataRoot,
            ConfigFile: Path.Combine(dataRoot, "config.json"),
            LogDirectory: Path.Combine(localAppData, "ShoresVid", "logs"));
    }

    /// <summary>Resolve the paths the Windows deployment uses.</summary>
    public static AppPaths ForCurrentMachine() => Resolve(
        programData: Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        localAppData: Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
}
