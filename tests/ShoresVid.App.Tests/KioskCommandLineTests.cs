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
        Assert.Empty(parsed.Remaining);
    }
}
