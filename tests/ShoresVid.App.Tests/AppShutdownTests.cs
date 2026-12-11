using ShoresVid.App;

namespace ShoresVid.App.Tests;

/// <summary>
/// The invalid-monitor path must request a failure exit, not a plain close. Close() lets the
/// desktop lifetime choose its default 0, which was the bug: the documented nonzero exit existed
/// only on paper. This is the lifetime seam the window calls.
/// </summary>
public class AppShutdownTests
{
    [Fact]
    public void An_unusable_monitor_requests_exit_code_two()
    {
        int? requested = null;

        var handled = AppShutdown.RequestInvalidMonitor(code => requested = code);

        Assert.True(handled);
        Assert.Equal(2, requested);
        Assert.NotEqual(0, requested);
    }

    [Fact]
    public void The_invalid_monitor_exit_code_matches_the_documented_command_line_failure()
    {
        // Program returns 2 for a syntax error before the app starts; the out-of-range monitor
        // must report the same failure code rather than a second meaning of "bad command line".
        Assert.Equal(2, AppShutdown.InvalidMonitorExitCode);
    }

    [Fact]
    public void Without_a_lifetime_there_is_nothing_to_shut_down()
    {
        Assert.False(AppShutdown.RequestInvalidMonitor(null));
    }
}
