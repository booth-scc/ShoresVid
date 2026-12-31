using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin determinism and the pure-Core
/// boundary: the same observation sequence and timestamps produce identical updates; the tracker
/// has no NDI, ONNX or Avalonia reference and no wall clock; and the wider Follow module and Core
/// project keep the same dependency boundary.
/// </summary>
public class PersonTrackerDeterminismTests
{
    private static readonly string[] ForbiddenDependencies =
    [
        "Avalonia",
        "Microsoft.ML.OnnxRuntime",
        "OnnxRuntime",
        "InferenceSession",
        "Processing.NDI",
        "ShoresVid.Core.Previews",
        "ShoresVid.Core.Cameras",
        "ShoresVid.Core.Actuation",
        "ShoresVid.Core.Safety",
        "ShoresVid.Core.Switcher",
        "ShoresVid.Core.Logging",
        "ShoresVid.Core.Configuration",
        "ShoresVid.App",
        "ShoresVid.Prototype",
        "global::",
    ];

    private static readonly Regex WallClock = new(
        @"\b(?:DateTime|DateTimeOffset)\s*\.\s*(?:Utc)?Now\b" +
        @"|\bStopwatch\b" +
        @"|\bEnvironment\s*\.\s*TickCount(?:64)?\b" +
        @"|\bTimeProvider\s*\.\s*System\b" +
        @"|\bThread\s*\.\s*Sleep\b" +
        @"|\bTask\s*\.\s*Delay\b",
        RegexOptions.CultureInvariant);

    [Fact]
    public void The_same_observation_sequence_and_timestamps_produce_identical_updates()
    {
        var first = RunSequence();
        var second = RunSequence();

        Assert.Equal(first.Count, second.Count);
        for (var i = 0; i < first.Count; i++)
        {
            Assert.Equal(first[i], second[i]);
        }
    }

    [Fact]
    public void The_tracking_source_has_no_NDI_ONNX_Avalonia_or_wall_clock_reference()
    {
        var tracking = TestRepository.PathTo("src", "ShoresVid.Core", "Follow", "Tracking");
        var files = Directory.GetFiles(tracking, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var code = StripCommentsAndStrings(File.ReadAllText(file));
            var findings = FindForbiddenTrackingReferences(code);
            Assert.True(
                findings.Count == 0,
                $"{Path.GetFileName(file)} has forbidden tracking references: {string.Join(", ", findings)}");
        }
    }

    [Fact]
    public void The_tracking_guard_catches_NDI_ONNX_Avalonia_and_wall_clock_mutations()
    {
        var cases = new[]
        {
            "using Avalonia;",
            "using ShoresVid.Core.Previews;",
            "using ShoresVid.Core.Cameras;",
            "global::Microsoft.ML.OnnxRuntime.InferenceSession session;",
            "var now = DateTime.UtcNow;",
            "var now = DateTimeOffset.UtcNow;",
            "var started = System.Diagnostics.Stopwatch.GetTimestamp();",
            "var started = global::System.Diagnostics.Stopwatch.GetTimestamp();",
            "var tick = Environment.TickCount64;",
            "await Task.Delay(10);",
        };

        foreach (var mutation in cases)
        {
            var findings = FindForbiddenTrackingReferences(StripCommentsAndStrings(mutation));
            Assert.True(findings.Count > 0, $"The tracking guard missed mutation: {mutation}");
        }
    }

    [Fact]
    public void The_tracking_source_does_not_reference_other_Follow_types()
    {
        var tracking = TestRepository.PathTo("src", "ShoresVid.Core", "Follow", "Tracking");
        var outsideTypes = FindFollowTypeNamesOutsideTracking();
        Assert.NotEmpty(outsideTypes);

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            // Shared pure data/geometry types the tracker's contract legitimately names.
            "FramingRule",
            "PreviewGeometry",
            "TargetObservation",
        };

        foreach (var file in Directory.GetFiles(tracking, "*.cs", SearchOption.AllDirectories))
        {
            var code = StripCommentsAndStrings(File.ReadAllText(file));
            var findings = FindOutsideFollowReferences(code, outsideTypes, allowed);
            Assert.True(
                findings.Count == 0,
                $"{Path.GetFileName(file)} references Follow types outside Tracking: {string.Join(", ", findings)}");
        }

        // The guard catches a new dependency on the runtime/controller while allowing the frame types.
        Assert.Contains(
            "FramingController",
            FindOutsideFollowReferences(
                "var controller = new FramingController(FramingRule.Default, setup, pose);",
                outsideTypes,
                allowed));
        Assert.Contains(
            "FollowRuntime",
            FindOutsideFollowReferences("FollowRuntime runtime = null!;", outsideTypes, allowed));
        Assert.Empty(
            FindOutsideFollowReferences(
                "var eye = FramingRule.Default.EyeLineFraction * PreviewGeometry.DefaultHeight;",
                outsideTypes,
                allowed));
    }

    [Fact]
    public void The_whole_Follow_module_has_no_Avalonia_ONNX_NDI_or_prototype_reference()
    {
        var follow = TestRepository.PathTo("src", "ShoresVid.Core", "Follow");
        var files = Directory.GetFiles(follow, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var forbidden = new[]
        {
            "Avalonia",
            "Microsoft.ML.OnnxRuntime",
            "OnnxRuntime",
            "InferenceSession",
            "Processing.NDI",
            "ShoresVid.App",
            "ShoresVid.Prototype",
            "prototypes/",
            "global::",
        };

        foreach (var file in files)
        {
            var code = StripCommentsAndStrings(File.ReadAllText(file));
            foreach (var token in forbidden)
            {
                Assert.False(
                    code.Contains(token, StringComparison.Ordinal),
                    $"{file} has forbidden Follow dependency '{token}'.");
            }
        }
    }

    [Fact]
    public void The_Core_project_has_no_Avalonia_NDI_or_prototype_package_or_project_reference()
    {
        var projectPath = TestRepository.PathTo("src", "ShoresVid.Core", "ShoresVid.Core.csproj");
        var document = XDocument.Load(projectPath);

        var projectReferences = document.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        Assert.Empty(projectReferences);

        var references = document.Descendants("Reference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        Assert.Empty(references);

        var packages = document.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Microsoft.ML.OnnxRuntime.DirectML"], packages);
    }

    [Fact]
    public void The_tracker_types_expose_no_forbidden_dependency_type()
    {
        var assembly = typeof(PersonTracker).Assembly;
        Assert.Equal("ShoresVid.Core", assembly.GetName().Name);

        var referencedAssemblies = assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();
        Assert.DoesNotContain(referencedAssemblies, name =>
            name.Contains("Avalonia", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("NDI", StringComparison.OrdinalIgnoreCase));

        var trackingTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "PersonTracker",
            "TrackerOptions",
            "TrackerState",
            "TrackerUpdate",
            "FramingPoint",
            "SpatialHsvHistogram",
            "ConstantVelocityKalman",
            "HungarianAssignment",
        };
        var trackingTypes = assembly.GetTypes()
            .Where(type =>
                type.Namespace == "ShoresVid.Core.Follow" &&
                trackingTypeNames.Contains(type.Name))
            .ToArray();
        Assert.NotEmpty(trackingTypes);

        foreach (var type in trackingTypes)
        {
            foreach (var signatureType in SignatureTypes(type))
            {
                foreach (var referenced in Expand(signatureType))
                {
                    var fullName = referenced.FullName ?? referenced.Name;
                    Assert.False(
                        IsForbiddenTrackingType(referenced),
                        $"{type.Name} exposes forbidden dependency type {fullName}.");
                }
            }
        }
    }

    private static List<string> FindForbiddenTrackingReferences(string code)
    {
        var findings = new List<string>();
        foreach (var token in ForbiddenDependencies)
        {
            if (code.Contains(token, StringComparison.Ordinal))
            {
                findings.Add(token);
            }
        }

        foreach (Match match in WallClock.Matches(code))
        {
            findings.Add(match.Value);
        }

        return findings;
    }

    private static HashSet<string> FindFollowTypeNamesOutsideTracking()
    {
        var follow = TestRepository.PathTo("src", "ShoresVid.Core", "Follow");
        var declaration = new Regex(
            @"\b(?:class|record(?:\s+(?:class|struct))?|enum|interface|struct)\s+(?<name>[A-Z][A-Za-z0-9_]*)\b",
            RegexOptions.CultureInvariant);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(follow, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var code = StripCommentsAndStrings(File.ReadAllText(file));
            foreach (Match match in declaration.Matches(code))
            {
                names.Add(match.Groups["name"].Value);
            }
        }

        return names;
    }

    private static List<string> FindOutsideFollowReferences(
        string code,
        IEnumerable<string> outsideTypes,
        HashSet<string> allowed)
    {
        var findings = new List<string>();
        foreach (var name in outsideTypes)
        {
            if (allowed.Contains(name))
            {
                continue;
            }

            if (Regex.IsMatch(code, $@"\b{Regex.Escape(name)}\b", RegexOptions.CultureInvariant))
            {
                findings.Add(name);
            }
        }

        return findings;
    }

    private static bool IsForbiddenTrackingType(Type type)
    {
        if (type.IsGenericParameter)
        {
            return false;
        }

        var fullName = type.FullName ?? type.Name;
        return fullName.StartsWith("Avalonia", StringComparison.Ordinal) ||
               fullName.StartsWith("Microsoft.ML.OnnxRuntime", StringComparison.Ordinal) ||
               fullName.StartsWith("Processing.NDI", StringComparison.Ordinal) ||
               fullName.StartsWith("ShoresVid.Core.Previews", StringComparison.Ordinal) ||
               fullName.StartsWith("ShoresVid.Core.Cameras", StringComparison.Ordinal) ||
               fullName.StartsWith("ShoresVid.Core.Actuation", StringComparison.Ordinal) ||
               type == typeof(System.Diagnostics.Stopwatch) ||
               type == typeof(TimeProvider) ||
               type == typeof(DateTime) ||
               type == typeof(DateTimeOffset);
    }

    private static IEnumerable<Type> SignatureTypes(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.DeclaredOnly;

        if (type.BaseType is { } baseType)
        {
            yield return baseType;
        }

        foreach (var implemented in type.GetInterfaces())
        {
            yield return implemented;
        }

        foreach (var field in type.GetFields(flags))
        {
            yield return field.FieldType;
        }

        foreach (var property in type.GetProperties(flags))
        {
            yield return property.PropertyType;
        }

        foreach (var eventInfo in type.GetEvents(flags))
        {
            if (eventInfo.EventHandlerType is { } handlerType)
            {
                yield return handlerType;
            }
        }

        foreach (var method in type.GetMethods(flags))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }

        foreach (var constructor in type.GetConstructors(flags))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }
    }

    private static IEnumerable<Type> Expand(Type root)
    {
        var seen = new HashSet<Type>();
        var pending = new Stack<Type>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            yield return current;

            if (current.IsGenericParameter)
            {
                foreach (var constraint in current.GetGenericParameterConstraints())
                {
                    pending.Push(constraint);
                }

                continue;
            }

            if (current.HasElementType && current.GetElementType() is { } element)
            {
                pending.Push(element);
            }

            if (current.IsGenericType)
            {
                foreach (var argument in current.GetGenericArguments())
                {
                    pending.Push(argument);
                }
            }
        }
    }

    private static string StripCommentsAndStrings(string source)
    {
        var builder = new StringBuilder(source.Length);
        var index = 0;
        while (index < source.Length)
        {
            var current = source[index];
            var next = index + 1 < source.Length ? source[index + 1] : '\0';

            if (current == '/' && next == '/')
            {
                index += 2;
                while (index < source.Length && source[index] != '\n')
                {
                    index++;
                }

                builder.Append('\n');
                continue;
            }

            if (current == '/' && next == '*')
            {
                index += 2;
                while (index + 1 < source.Length && !(source[index] == '*' && source[index + 1] == '/'))
                {
                    index++;
                }

                index = Math.Min(source.Length, index + 2);
                builder.Append(' ');
                continue;
            }

            if (current == '@' && next == '"')
            {
                index += 2;
                while (index < source.Length)
                {
                    if (source[index] == '"')
                    {
                        if (index + 1 < source.Length && source[index + 1] == '"')
                        {
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    index++;
                }

                builder.Append(' ');
                continue;
            }

            if (current == '"')
            {
                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == '"')
                    {
                        index++;
                        break;
                    }

                    index++;
                }

                builder.Append(' ');
                continue;
            }

            if (current == '\'')
            {
                index++;
                while (index < source.Length)
                {
                    if (source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == '\'')
                    {
                        index++;
                        break;
                    }

                    index++;
                }

                builder.Append(' ');
                continue;
            }

            builder.Append(current);
            index++;
        }

        return builder.ToString();
    }

    private static List<TrackerUpdate> RunSequence()
    {
        var tracker = new PersonTracker();
        var updates = new List<TrackerUpdate>();

        void Step(IReadOnlyList<ShoresVid.Core.Perception.PersonObservation> people, double seconds, params (ShoresVid.Core.Perception.PersonBox Box, (byte B, byte G, byte R) Colour)[] torsos)
        {
            var frame = TrackerTestScene.Frame(torsos);
            updates.Add(TrackerTestScene.Update(tracker, people, seconds, frame));
        }

        var red = TrackerTestScene.Centred(200);
        var blue = TrackerTestScene.Centred(500);
        Step([red, blue], 0, (red.Box, TrackerTestScene.Red), (blue.Box, TrackerTestScene.Blue));

        red = TrackerTestScene.Centred(206);
        blue = TrackerTestScene.Centred(493);
        Step([red, blue], 0.1, (red.Box, TrackerTestScene.Red), (blue.Box, TrackerTestScene.Blue));

        // Near crossing: the red torso wins the histogram tie-breaker.
        red = TrackerTestScene.Centred(340);
        blue = TrackerTestScene.Centred(280);
        Step([red, blue], 0.2, (red.Box, TrackerTestScene.Red), (blue.Box, TrackerTestScene.Blue));

        // Missing observations coast, then become Lost.
        for (var i = 3; i <= 14; i++)
        {
            updates.Add(TrackerTestScene.Update(tracker, [], i * 0.1));
        }

        // Same identity reappears and resumes.
        red = TrackerTestScene.Centred(430);
        Step([red], 1.5, (red.Box, TrackerTestScene.Red));
        red = TrackerTestScene.Centred(436);
        Step([red], 1.6, (red.Box, TrackerTestScene.Red));

        return updates;
    }
}
