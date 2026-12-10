namespace ShoresVid.App;

/// <summary>What the command line asked for before the config loader sees it.</summary>
public sealed record KioskArguments(
    bool Requested,
    int? Monitor,
    string? Error,
    IReadOnlyList<string> Remaining);

/// <summary>
/// The display flags are consumed here so that the config loader keeps its single-option contract:
/// it never needs to know kiosk or monitor exists. <c>--monitor &lt;n&gt;</c> is a 1-based monitor
/// number, so a kiosk booth with two screens can name the operator screen.
/// </summary>
public static class KioskCommandLine
{
    public const string Flag = "--kiosk";
    public const string MonitorFlag = "--monitor";

    public static KioskArguments Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var requested = false;
        int? monitor = null;
        string? error = null;
        var remaining = new List<string>(args.Count);

        for (var index = 0; index < args.Count; index++)
        {
            var arg = args[index];

            if (string.Equals(arg, Flag, StringComparison.Ordinal))
            {
                requested = true;
                continue;
            }

            if (!string.Equals(arg, MonitorFlag, StringComparison.Ordinal))
            {
                remaining.Add(arg);
                continue;
            }

            if (monitor is not null)
            {
                error ??= "The --monitor option was given more than once. Name one monitor number.";
                index = SkipValue(args, index);
                continue;
            }

            if (index + 1 >= args.Count ||
                !int.TryParse(args[index + 1], out var number) ||
                number < 1)
            {
                error ??=
                    "The --monitor option needs a monitor number of 1 or more, for example --monitor 2.";
                index = SkipValue(args, index);
                continue;
            }

            monitor = number;
            index++;
        }

        return new KioskArguments(requested, monitor, error, remaining);
    }

    private static int SkipValue(IReadOnlyList<string> args, int index) =>
        index + 1 < args.Count && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
            ? index + 1
            : index;
}
