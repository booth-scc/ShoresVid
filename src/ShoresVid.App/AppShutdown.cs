namespace ShoresVid.App;

/// <summary>
/// The one way the app asks Avalonia to stop with a failure code. Closing the window is not used
/// for this: Close() lets the desktop lifetime shut down with its default 0, which would report an
/// invalid --monitor as success. The lifetime seam keeps the exit code testable without a display.
/// </summary>
public static class AppShutdown
{
    /// <summary>The documented exit code for an unusable command line or monitor choice.</summary>
    public const int InvalidMonitorExitCode = 2;

    public static bool RequestInvalidMonitor(Action<int>? shutdown)
    {
        if (shutdown is null)
        {
            return false;
        }

        shutdown(InvalidMonitorExitCode);
        return true;
    }
}
