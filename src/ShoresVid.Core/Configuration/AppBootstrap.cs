namespace ShoresVid.Core.Configuration;

/// <summary>Everything the shell needs to know before the first frame is drawn.</summary>
public sealed record AppStartup(
    string ConfigPath,
    bool UsedConfigOverride,
    ConfigLoadResult? Config,
    IReadOnlyList<ConfigError> StartupErrors)
{
    /// <summary>Startup errors and config errors, in the order a human should read them.</summary>
    public IReadOnlyList<ConfigError> AllErrors =>
        StartupErrors.Count > 0 ? StartupErrors : Config?.Errors ?? [];

    public bool IsValid => AllErrors.Count == 0;
}

/// <summary>
/// Resolves the config path, checks the default data root is writable, and loads the config.
/// A failure is returned as named errors; it is never papered over with a default path.
/// </summary>
public static class AppBootstrap
{
    public static AppStartup Load(
        IReadOnlyList<string> args,
        AppPaths paths,
        Action<string>? ensureDataRootWritable = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(paths);

        var commandLine = CommandLine.Parse(args);
        if (!commandLine.IsValid)
        {
            return new AppStartup(
                ConfigPath: commandLine.ConfigPath ?? paths.ConfigFile,
                UsedConfigOverride: commandLine.ConfigPath is not null,
                Config: null,
                StartupErrors: commandLine.Errors);
        }

        if (commandLine.ConfigPath is not null)
        {
            var overridePath = Path.GetFullPath(commandLine.ConfigPath);
            return new AppStartup(
                ConfigPath: overridePath,
                UsedConfigOverride: true,
                Config: ConfigLoader.Load(overridePath),
                StartupErrors: []);
        }

        var probe = ensureDataRootWritable ?? EnsureDirectoryWritable;
        try
        {
            probe(paths.DataRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppStartup(
                ConfigPath: paths.ConfigFile,
                UsedConfigOverride: false,
                Config: null,
                StartupErrors:
                [
                    new ConfigError(
                        ConfigErrorCodes.DataRootNotWritable,
                        $"Cannot write to the ShoresVid data folder '{paths.DataRoot}': {exception.Message}. " +
                        "Fix: grant this Windows account write access to that folder, or pass --config <path> " +
                        "to use a config file elsewhere. The app will not silently fall back to another folder."),
                ]);
        }

        return new AppStartup(
            ConfigPath: paths.ConfigFile,
            UsedConfigOverride: false,
            Config: ConfigLoader.Load(paths.ConfigFile),
            StartupErrors: []);
    }

    /// <summary>
    /// Create the folder and prove it is writable with a real file. %ProgramData% exists but is
    /// administrator-owned, so "the directory exists" is not enough.
    /// </summary>
    public static void EnsureDirectoryWritable(string directory)
    {
        Directory.CreateDirectory(directory);
        var probePath = Path.Combine(directory, $".shoresvid-write-probe-{Guid.NewGuid():N}");

        try
        {
            File.WriteAllText(probePath, "ShoresVid write check");
        }
        finally
        {
            if (File.Exists(probePath))
            {
                File.Delete(probePath);
            }
        }
    }
}
