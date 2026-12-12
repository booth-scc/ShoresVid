namespace ShoresVid.App;

/// <summary>
/// Maps the 1-based <c>--monitor</c> number to Avalonia's zero-based screen list. The app refuses
/// a number that names no attached monitor rather than quietly opening on the wrong screen.
/// </summary>
public static class MonitorSelection
{
    public static bool TryResolve(
        int requested,
        int monitorCount,
        out int index,
        out string error)
    {
        if (monitorCount <= 0)
        {
            index = -1;
            error = "No monitors are attached, so --monitor cannot be honoured.";
            return false;
        }

        if (requested < 1 || requested > monitorCount)
        {
            index = -1;
            error =
                $"Monitor {requested} does not exist; this PC has {monitorCount} monitor(s). " +
                "Use a number from 1 to the attached count.";
            return false;
        }

        index = requested - 1;
        error = string.Empty;
        return true;
    }
}
