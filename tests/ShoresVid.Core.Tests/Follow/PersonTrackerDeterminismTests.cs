using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin determinism and the pure-Core
/// boundary: the same observation sequence and timestamps produce identical updates, and the
/// tracker source takes no NDI, ONNX or Avalonia dependency.
/// </summary>
public class PersonTrackerDeterminismTests
{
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
    public void The_tracker_source_has_no_NDI_ONNX_or_Avalonia_using_directive()
    {
        var root = FindRepositoryRoot();
        var tracking = Path.Combine(root, "src", "ShoresVid.Core", "Follow", "Tracking");
        var files = Directory.GetFiles(tracking, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var forbidden = new[]
        {
            "Avalonia",
            "Microsoft.ML.OnnxRuntime",
            "ShoresVid.Core.Previews",
            "ShoresVid.Core.Cameras",
            "Processing.NDI",
        };

        foreach (var file in files)
        {
            foreach (var line in File.ReadLines(file))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith("using ", StringComparison.Ordinal))
                    continue;

                foreach (var name in forbidden)
                {
                    Assert.DoesNotContain(name, trimmed, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        Assert.Equal("ShoresVid.Core", typeof(PersonTracker).Assembly.GetName().Name);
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

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Repository root (ShoresVid.slnx) not found.");
    }
}
