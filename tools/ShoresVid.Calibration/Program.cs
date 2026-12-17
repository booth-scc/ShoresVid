using System.Globalization;
using ShoresVid.Calibration.Calibration;
using ShoresVid.Calibration.Visca;

return await Cli.RunAsync(args);

internal static class Cli
{
    private const string Usage = """
        ShoresVid camera calibration (VISCA over IP, UDP 52381).

        Usage:
          ShoresVid.Calibration [options]

        Options:
          --dry-run                  Print the packet plan a live run would send. Sends nothing.
          --camera <id[,id]>         Cameras to run (cam-1, cam-2s, cam-3, cam-4). Default: all X4s.
          --out <path>               Output file. Default: calibration/cameras.json at the repo root.
          --space signed|unsigned    Position space. Default: signed, or ask in an interactive run.
          --angles operator|range    Counts-per-degree source. Default: operator if interactive, else range.
          --wide-end low|high        Assume which end of the zoom is wide, to measure speed without a
                                     prompt. Unverified: zoom.wideEnd stays null and the speed method
                                     records the assumption (ADR 0005).
          --non-interactive          Never prompt. Implies --angles range and no HFOV capture.
          --timeout <ms>             Inquiry reply timeout. Default: 300.
          --attempts <n>             Retries per unanswered datagram. Default: 3.
          -h, --help                 This text.

        The live run requires the cameras powered on 192.168.10.0/24 and reachable on UDP 52381.
        It never guesses: a camera that does not answer is reported with its ICMP/TCP/VISCA evidence
        and no entry is written for it.
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return 2;
        }

        if (options.Help)
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var selected = options.Cameras.Count > 0
            ? options.Cameras
                  .Select(id => CameraCatalog.Find(id)
                      ?? throw new ArgumentException($"Unknown camera id '{id}'."))
                  .ToArray()
            : CameraCatalog.All.Where(c => !c.Fixed).ToArray();

        var outputPath = CalibrationStore.ResolveOutputPath(options.OutputPath);

        if (options.DryRun)
        {
            Console.WriteLine($"Dry run: no packets are sent. Output would be {outputPath}.");
            Console.WriteLine();
            var assumptions = CalibrationPlan.DefaultAssumptions with { Space = options.Space };
            foreach (var camera in selected)
            {
                var plan = CalibrationPlan.BuildFull(camera, assumptions);
                Console.WriteLine(DryRunWriter.Render(camera, plan, assumptions));
            }

            return 0;
        }

        if (!options.Interactive && options.Angles == AngleSource.Operator)
        {
            Console.Error.WriteLine("--angles operator needs an interactive run to read protractor angles.");
            return 2;
        }

        var prompt = options.Interactive
            ? new Func<string, string?>(_ => Console.ReadLine())
            : _ => null;

        var runOptions = new RunOptions(
            outputPath,
            options.Space,
            options.Angles,
            options.Interactive,
            TimeSpan.FromMilliseconds(options.TimeoutMs),
            options.Attempts)
        {
            WideEnd = options.WideEnd,
        };

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        var runner = new CalibrationRunner(Console.Out, Console.Error, prompt);
        var summary = await runner
            .RunAsync(selected, runOptions, cancellation.Token)
            .ConfigureAwait(false);

        Console.WriteLine();
        Console.WriteLine(
            $"Measured: {summary.Measured}; fixed/skipped: {summary.Fixed}; failed: {summary.Failed}.");
        if (summary.FailedIds.Count > 0)
        {
            Console.WriteLine($"Failed cameras: {string.Join(", ", summary.FailedIds)}");
            Console.WriteLine("A failed camera is a finding, not a blocker. Re-run when it is powered.");
        }

        return summary.Failed > 0 ? 1 : 0;
    }

    private sealed class Options
    {
        public bool DryRun { get; private set; }

        public bool Help { get; private set; }

        public bool Interactive { get; private set; } = true;

        public List<string> Cameras { get; } = [];

        public string? OutputPath { get; private set; }

        public string? WideEnd { get; private set; }

        public PositionSpace Space { get; private set; } = PositionSpace.Signed;

        public AngleSource Angles { get; private set; } = AngleSource.Operator;

        public int TimeoutMs { get; private set; } = 300;

        public int Attempts { get; private set; } = 3;

        public static Options Parse(string[] args)
        {
            var options = new Options();
            var anglesSpecified = false;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                switch (arg)
                {
                    case "--dry-run":
                        options.DryRun = true;
                        break;
                    case "-h":
                    case "--help":
                        options.Help = true;
                        break;
                    case "--non-interactive":
                        options.Interactive = false;
                        break;
                    case "--camera":
                        var ids = Take(args, ref i);
                        foreach (var id in ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            options.Cameras.Add(id);
                        }
                        break;
                    case "--out":
                        options.OutputPath = Take(args, ref i);
                        break;
                    case "--space":
                        options.Space = ParseSpace(Take(args, ref i));
                        break;
                    case "--wide-end":
                        options.WideEnd = ParseWideEnd(Take(args, ref i));
                        break;
                    case "--angles":
                        options.Angles = ParseAngles(Take(args, ref i));
                        anglesSpecified = true;
                        break;
                    case "--timeout":
                        options.TimeoutMs = ParsePositiveInt(Take(args, ref i), "--timeout");
                        break;
                    case "--attempts":
                        options.Attempts = ParsePositiveInt(Take(args, ref i), "--attempts");
                        break;
                    default:
                        throw new ArgumentException($"Unknown option '{arg}'.");
                }
            }

            if (!options.Interactive && !anglesSpecified)
            {
                options.Angles = AngleSource.Range;
            }

            return options;
        }

        private static string Take(string[] args, ref int index)
        {
            index++;
            if (index >= args.Length)
            {
                throw new ArgumentException($"Option '{args[index - 1]}' needs a value.");
            }

            return args[index];
        }

        private static PositionSpace ParseSpace(string value) => value.ToLowerInvariant() switch
        {
            "signed" => PositionSpace.Signed,
            "unsigned" => PositionSpace.Unsigned,
            _ => throw new ArgumentException($"Unknown position space '{value}'; use signed or unsigned."),
        };

        private static AngleSource ParseAngles(string value) => value.ToLowerInvariant() switch
        {
            "operator" => AngleSource.Operator,
            "range" => AngleSource.Range,
            _ => throw new ArgumentException($"Unknown angle source '{value}'; use operator or range."),
        };

        private static string ParseWideEnd(string value) => value.ToLowerInvariant() switch
        {
            "low" => "low",
            "high" => "high",
            _ => throw new ArgumentException($"Unknown wide end '{value}'; use low or high."),
        };

        private static int ParsePositiveInt(string value, string option) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                ? parsed
                : throw new ArgumentException($"{option} needs a positive integer, got '{value}'.");
    }
}
