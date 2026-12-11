using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Tests;

public class CommandLineTests
{
    [Fact]
    public void No_arguments_means_the_default_config_path()
    {
        var options = CommandLine.Parse([]);

        Assert.Null(options.ConfigPath);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void Config_override_is_read_from_the_next_argument()
    {
        var options = CommandLine.Parse(["--config", @"C:\booth\config.json"]);

        Assert.Equal(@"C:\booth\config.json", options.ConfigPath);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void Config_override_is_read_from_an_equals_argument()
    {
        var options = CommandLine.Parse([@"--config=C:\booth\config.json"]);

        Assert.Equal(@"C:\booth\config.json", options.ConfigPath);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void A_config_override_without_a_value_is_named_and_actionable()
    {
        var options = CommandLine.Parse(["--config"]);

        Assert.Null(options.ConfigPath);
        var error = Assert.Single(options.Errors);
        Assert.Equal(ConfigErrorCodes.CliConfigMissingValue, error.Code);
        Assert.Contains("--config <path>", error.Message);
    }

    [Fact]
    public void A_repeated_config_override_is_rejected_rather_than_picking_one()
    {
        var options = CommandLine.Parse(["--config", "a.json", "--config", "b.json"]);

        Assert.Contains(options.Errors, e => e.Code == ConfigErrorCodes.CliConfigRepeated);
    }

    [Fact]
    public void An_unknown_option_is_rejected_and_names_itself()
    {
        var options = CommandLine.Parse(["--fullscreen"]);

        var error = Assert.Single(options.Errors);
        Assert.Equal(ConfigErrorCodes.CliUnknownOption, error.Code);
        Assert.Contains("--fullscreen", error.Message);
    }
}
