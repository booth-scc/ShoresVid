using System.Reflection;
using System.Text.RegularExpressions;
using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>
/// <c>docs/research/birddog-x4-visca.md</c> is the allow-list for what may go on the wire (§1.1,
/// §2.2, §5.1). A plausible-looking Sony byte sequence that is absent from the note is how an
/// invented zoom "stop" (<c>81 01 04 07 03 FF</c>, actually <em>wide</em>) once reached a command
/// builder and was certified by its own test. These checks make that class of error mechanical:
/// every builder must emit a documented signature, the builder surface may not grow silently, and
/// no source file may spell an undocumented signature anywhere.
/// </summary>
public class ViscaCommandSurfaceTests
{
    private static readonly string[] DocumentedSignatures =
    [
        "81 01 06 02", // absolute pan/tilt
        "81 01 04 47", // absolute zoom
        "81 01 06 01", // pan/tilt stop
        "81 09 06 12", // pan/tilt position inquiry
        "81 09 04 47", // zoom position inquiry
    ];

    private static readonly Regex HexCommand = new(@"\b81\s+01\s+(?<cmd>04|06)\s+(?<sub>[0-9A-Fa-f]{2})\b");
    private static readonly Regex HexInquiry = new(@"\b81\s+09\s+(?<sub1>[0-9A-Fa-f]{2})\s+(?<sub2>[0-9A-Fa-f]{2})\b");
    private static readonly Regex ByteCommand = new(@"0x81\s*,\s*0x01\s*,\s*0x(?<cmd>04|06)\s*,\s*0x(?<sub>[0-9A-Fa-f]{2})\b");
    private static readonly Regex ByteInquiry = new(@"0x81\s*,\s*0x09\s*,\s*0x(?<sub1>[0-9A-Fa-f]{2})\s*,\s*0x(?<sub2>[0-9A-Fa-f]{2})\b");

    [Fact]
    public void Every_command_builder_emits_a_documented_signature()
    {
        var payloads = new[]
        {
            ViscaCommands.PanTiltAbsolute(panCounts: 0, tiltCounts: 0, panSpeed: 1, tiltSpeed: 1),
            ViscaCommands.ZoomAbsolute(0),
            ViscaCommands.PanTiltStop(),
            ViscaCommands.PanTiltDirect(panSpeed: 6, tiltSpeed: 3, panDirection: ViscaCommands.PanRight, tiltDirection: ViscaCommands.TiltUp),
            ViscaCommands.PanTiltVelocity(panVelocity: -6, tiltVelocity: 3),
            ViscaCommands.PanTiltPositionInquiry(),
            ViscaCommands.ZoomPositionInquiry(),
        };

        foreach (var payload in payloads)
        {
            var signature = Signature(payload);
            Assert.Contains(signature, DocumentedSignatures);
        }
    }

    [Fact]
    public void The_builder_surface_has_not_grown_without_a_documented_shape()
    {
        var builders = typeof(ViscaCommands)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(byte[]))
            .Where(method =>
                method.Name.EndsWith("Absolute") ||
                method.Name.EndsWith("Stop") ||
                method.Name.EndsWith("Inquiry") ||
                method.Name.EndsWith("Direct") ||
                method.Name.EndsWith("Velocity"))
            .Select(method => method.Name)
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                "PanTiltAbsolute",
                "PanTiltDirect",
                "PanTiltPositionInquiry",
                "PanTiltStop",
                "PanTiltVelocity",
                "ZoomAbsolute",
                "ZoomPositionInquiry",
            ],
            builders);
    }

    [Fact]
    public void No_source_file_contains_an_undocumented_command_signature()
    {
        var root = FindRepositoryRoot();
        var offenders = new List<string>();

        foreach (var file in SourceFiles(root))
        {
            var text = File.ReadAllText(file);
            Collect(text, file, HexCommand, "81 01 ", offenders);
            Collect(text, file, HexInquiry, "81 09 ", offenders);
            Collect(text, file, ByteCommand, "81 01 ", offenders);
            Collect(text, file, ByteInquiry, "81 09 ", offenders);
        }

        Assert.True(
            offenders.Count == 0,
            "Undocumented VISCA command signatures (add the documented form, or remove the byte sequence):"
                + Environment.NewLine
                + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void The_scan_rejects_the_invented_zoom_stop()
    {
        // The exact byte sequence that once shipped as "zoom stop": 81 01 04 07 03 FF is Sony's wide.
        var offenders = new List<string>();
        Collect("81 01 04 07 03 FF", "memory.cs", HexCommand, "81 01 ", offenders);
        Collect("[0x81, 0x01, 0x04, 0x07, 0x03, 0xFF]", "memory.cs", ByteCommand, "81 01 ", offenders);

        Assert.NotEmpty(offenders);
    }

    private static void Collect(string text, string file, Regex pattern, string prefix, List<string> offenders)
    {
        foreach (Match match in pattern.Matches(text))
        {
            var groups = match.Groups;
            var signature = groups["sub"].Success
                ? $"{prefix}{groups["cmd"].Value.ToUpperInvariant()} {groups["sub"].Value.ToUpperInvariant()}"
                : $"{prefix}{groups["sub1"].Value.ToUpperInvariant()} {groups["sub2"].Value.ToUpperInvariant()}";

            if (!DocumentedSignatures.Contains(signature))
            {
                offenders.Add($"{file}: {signature}");
            }
        }
    }

    private static string Signature(byte[] payload) =>
        string.Join(' ', payload.Take(4).Select(value => value.ToString("X2")));

    private static IEnumerable<string> SourceFiles(string root)
    {
        foreach (var directory in new[] { "src", "prototypes", "tools" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var normalised = file.Replace('\\', '/');
                if (normalised.Contains("/bin/", StringComparison.Ordinal) ||
                    normalised.Contains("/obj/", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (ShoresVid.slnx) above the test output.");
    }
}
