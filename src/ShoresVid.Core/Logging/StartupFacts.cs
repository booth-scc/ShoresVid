using System.Runtime.InteropServices;

namespace ShoresVid.Core.Logging;

/// <summary>The facts the first log line records, so a support log says what was running.</summary>
public sealed record StartupFacts(
    string AppVersion,
    string ConfigPath,
    string OperatingSystem,
    string DotNetVersion)
{
    public static StartupFacts FromCurrentProcess(string appVersion, string configPath) => new(
        AppVersion: appVersion,
        ConfigPath: configPath,
        OperatingSystem: RuntimeInformation.OSDescription,
        DotNetVersion: RuntimeInformation.FrameworkDescription);

    public void Write(IAppLog log) => log.Information(
        "startup",
        "ShoresVid starting",
        ("app-version", AppVersion),
        ("config-path", ConfigPath),
        ("os", OperatingSystem),
        ("dotnet", DotNetVersion));
}
