namespace ShoresVid.Core.Configuration;

/// <summary>The parsed command line. <c>--config</c> is the only option the app accepts.</summary>
public sealed record CommandLineOptions(string? ConfigPath, IReadOnlyList<ConfigError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class CommandLine
{
    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? configPath = null;
        var errors = new List<ConfigError>();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg == "--config")
            {
                if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    errors.Add(new ConfigError(
                        ConfigErrorCodes.CliConfigMissingValue,
                        "The --config option needs a file path. Use --config <path>, for example --config C:\\ShoresVid\\config.json."));
                    continue;
                }

                configPath = TakeConfigPath(args[++i], configPath, errors);
            }
            else if (arg.StartsWith("--config=", StringComparison.Ordinal))
            {
                var value = arg["--config=".Length..];
                if (string.IsNullOrWhiteSpace(value))
                {
                    errors.Add(new ConfigError(
                        ConfigErrorCodes.CliConfigMissingValue,
                        "The --config option needs a file path. Use --config <path>, for example --config C:\\ShoresVid\\config.json."));
                    continue;
                }

                configPath = TakeConfigPath(value, configPath, errors);
            }
            else
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.CliUnknownOption,
                    $"Unknown option '{arg}'. The only option is --config <path>."));
            }
        }

        return new CommandLineOptions(configPath, errors);
    }

    private static string? TakeConfigPath(string value, string? existing, List<ConfigError> errors)
    {
        if (existing is not null)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.CliConfigRepeated,
                $"The --config option was given more than once ('{existing}' and '{value}'). Pass exactly one config file."));
            return existing;
        }

        return value;
    }
}
