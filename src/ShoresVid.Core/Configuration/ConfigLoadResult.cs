namespace ShoresVid.Core.Configuration;

/// <summary>
/// The outcome of reading a config file. A failure is a named list of errors, not an exception:
/// the shell has to show the volunteer why the app cannot start.
/// </summary>
public sealed class ConfigLoadResult
{
    private ConfigLoadResult(
        string configPath,
        ShoresVidConfig? config,
        string? calibrationPath,
        IReadOnlyList<ConfigError> errors)
    {
        ConfigPath = configPath;
        Config = config;
        CalibrationPath = calibrationPath;
        Errors = errors;
    }

    /// <summary>The absolute path the loader read (or tried to read).</summary>
    public string ConfigPath { get; }

    /// <summary>The validated config, or null when <see cref="Errors"/> is non-empty.</summary>
    public ShoresVidConfig? Config { get; }

    /// <summary>The resolved calibration file path, when one could be resolved.</summary>
    public string? CalibrationPath { get; }

    public IReadOnlyList<ConfigError> Errors { get; }

    public bool IsValid => Config is not null && Errors.Count == 0;

    public string DescribeErrors() =>
        Errors.Count == 0 ? "no errors" : string.Join(Environment.NewLine, Errors.Select(e => e.ToString()));

    internal static ConfigLoadResult Success(
        string configPath,
        ShoresVidConfig config,
        string? calibrationPath) =>
        new(configPath, config, calibrationPath, []);

    internal static ConfigLoadResult Failure(
        string configPath,
        IReadOnlyList<ConfigError> errors,
        string? calibrationPath = null) =>
        new(configPath, null, calibrationPath, errors);
}
