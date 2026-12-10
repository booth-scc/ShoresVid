using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Shell;

/// <summary>One row of the shell's camera list: what is configured, not what the switcher is doing.</summary>
public sealed record ShellCamera(string Id, string Name, string Kind, int SwitcherInput)
{
    public string Summary => $"{Name} ({Id}) · {Kind} · switcher input {SwitcherInput}";
}

/// <summary>
/// The placeholder operator shell's content. Live and Next deliberately carry no switcher
/// state: this build has no ATEM connection, and a guessed state would be worse than "unknown".
/// </summary>
public sealed class ShellModel
{
    public const string UnknownSwitcherText = "state unknown — switcher not connected";

    public ShellModel(
        string appVersion,
        AppStartup startup,
        IReadOnlyList<string>? startupWarnings = null)
    {
        ArgumentNullException.ThrowIfNull(startup);

        AppVersion = appVersion;
        ConfigPath = startup.ConfigPath;
        Cameras = startup.Config?.Config?.Cameras
            .Select(camera => new ShellCamera(
                camera.Id,
                camera.Name,
                camera.Kind == CameraKind.Ptz ? "PTZ" : "FIXED",
                camera.SwitcherInput))
            .ToArray() ?? [];
        ConfigErrors = startup.AllErrors;
        Warnings = startupWarnings ?? [];
    }

    public string AppVersion { get; }

    public string VersionText => $"ShoresVid {AppVersion}";

    public string ConfigPath { get; }

    public string ConfigPathText => $"Config: {ConfigPath}";

    public IReadOnlyList<ShellCamera> Cameras { get; }

    public IReadOnlyList<ConfigError> ConfigErrors { get; }

    public bool HasConfigErrors => ConfigErrors.Count > 0;

    public string ConfigErrorText => string.Join(
        Environment.NewLine,
        ConfigErrors.Select(error => $"{error.Code}: {error.Message}"));

    public bool HasNoCameras => Cameras.Count == 0;

    public IReadOnlyList<string> Warnings { get; }

    public bool HasWarnings => Warnings.Count > 0;

    public string WarningText => string.Join(Environment.NewLine, Warnings);

    public string LiveText => UnknownSwitcherText;

    public string NextText => UnknownSwitcherText;
}
