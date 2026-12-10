using ShoresVid.App;

namespace ShoresVid.App.Tests;

public class KioskCommandLineTests
{
    [Fact]
    public void Kiosk_is_off_by_default_and_the_config_options_are_untouched()
    {
        var parsed = KioskCommandLine.Parse(["--config", @"C:\booth\config.json"]);

        Assert.False(parsed.Requested);
        Assert.Equal(["--config", @"C:\booth\config.json"], parsed.Remaining);
    }

    [Fact]
    public void The_kiosk_flag_requests_kiosk_and_never_reaches_the_config_loader()
    {
        var parsed = KioskCommandLine.Parse(["--kiosk", "--config", @"C:\booth\config.json"]);

        Assert.True(parsed.Requested);
        Assert.Equal(["--config", @"C:\booth\config.json"], parsed.Remaining);
    }

    [Fact]
    public void The_kiosk_flag_is_accepted_after_other_options()
    {
        var parsed = KioskCommandLine.Parse(["--config", @"C:\booth\config.json", "--kiosk"]);

        Assert.True(parsed.Requested);
        Assert.Equal(["--config", @"C:\booth\config.json"], parsed.Remaining);
    }

    [Fact]
    public void Repeating_the_kiosk_flag_is_harmless()
    {
        var parsed = KioskCommandLine.Parse(["--kiosk", "--kiosk"]);

        Assert.True(parsed.Requested);
        Assert.Empty(parsed.Remaining);
    }

    [Fact]
    public void No_arguments_is_not_kiosk()
    {
        var parsed = KioskCommandLine.Parse([]);

        Assert.False(parsed.Requested);
        Assert.Null(parsed.Monitor);
        Assert.Null(parsed.Error);
        Assert.Empty(parsed.Remaining);
    }

    [Fact]
    public void The_monitor_option_is_consumed_and_never_reaches_the_config_loader()
    {
        var parsed = KioskCommandLine.Parse(
            ["--kiosk", "--monitor", "2", "--config", @"C:\booth\config.json"]);

        Assert.Null(parsed.Error);
        Assert.Equal(2, parsed.Monitor);
        Assert.Equal(["--config", @"C:\booth\config.json"], parsed.Remaining);
    }

    [Fact]
    public void The_monitor_option_may_come_last()
    {
        var parsed = KioskCommandLine.Parse(["--config", @"C:\booth\config.json", "--monitor", "1"]);

        Assert.Null(parsed.Error);
        Assert.Equal(1, parsed.Monitor);
        Assert.Equal(["--config", @"C:\booth\config.json"], parsed.Remaining);
    }

    [Theory]
    [InlineData("--monitor")]
    [InlineData("--monitor", "0")]
    [InlineData("--monitor", "-1")]
    [InlineData("--monitor", "second")]
    public void An_invalid_monitor_is_an_error_rather_than_being_ignored(params string[] arguments)
    {
        var parsed = KioskCommandLine.Parse(arguments);

        Assert.NotNull(parsed.Error);
        Assert.Null(parsed.Monitor);
    }

    [Fact]
    public void Repeating_the_monitor_option_is_an_error()
    {
        var parsed = KioskCommandLine.Parse(["--monitor", "1", "--monitor", "2"]);

        Assert.NotNull(parsed.Error);
        Assert.Contains("more than once", parsed.Error);
    }

    [Fact]
    public void A_monitor_number_that_names_no_screen_is_refused_with_the_count()
    {
        Assert.False(MonitorSelection.TryResolve(3, 2, out var index, out var error));

        Assert.Equal(-1, index);
        Assert.Contains("3", error);
        Assert.Contains("2 monitor", error);
    }

    [Fact]
    public void A_valid_one_based_monitor_number_maps_to_a_zero_based_screen()
    {
        Assert.True(MonitorSelection.TryResolve(2, 3, out var index, out var error));

        Assert.Equal(1, index);
        Assert.Empty(error);
    }
}
