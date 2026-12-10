namespace ShoresVid.App;

/// <summary>What the command line asked for before the config loader sees it.</summary>
public sealed record KioskArguments(bool Requested, IReadOnlyList<string> Remaining);

/// <summary>
/// The <c>--kiosk</c> flag is consumed here so that the config loader keeps its single-option
/// contract: it never needs to know kiosk exists.
/// </summary>
public static class KioskCommandLine
{
    public const string Flag = "--kiosk";

    public static KioskArguments Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var requested = false;
        var remaining = new List<string>(args.Count);

        foreach (var arg in args)
        {
            if (string.Equals(arg, Flag, StringComparison.Ordinal))
            {
                requested = true;
            }
            else
            {
                remaining.Add(arg);
            }
        }

        return new KioskArguments(requested, remaining);
    }
}
