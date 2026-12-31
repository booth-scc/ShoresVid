using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;
using Xunit.Abstractions;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// The narrow on-disk check against the checked-in ONNX models. It is skipped, with the searched
/// paths in the reason, when the files are absent. No test downloads a model; no camera, NDI source
/// or volunteer is involved.
/// </summary>
public class PerceptionOnDiskTests
{
    private readonly ITestOutputHelper _output;

    public PerceptionOnDiskTests(ITestOutputHelper output) => _output = output;

    private static string ModelsDirectory =>
        Path.Combine(FindRepositoryRoot(), "src", "ShoresVid.App", "Models");

    [ModelFilesFact]
    public void The_checked_in_models_load_on_DirectML_or_with_a_reasoned_CPU_fallback()
    {
        var log = new PerceptionRecordingLog();

        var result = PerceptionModelLoader.Load(ModelsDirectory, log, new PerceptionOptions());

        Assert.NotNull(result.Models);
        Assert.True(result.Availability.IsReady, result.Availability.Message);
        using var models = result.Models!;
        Assert.True(
            result.Availability.Provider is PerceptionExecutionProvider.DirectMl or PerceptionExecutionProvider.Cpu);
        _output.WriteLine($"Loaded on {result.Availability.Provider}: {result.Availability.Message}");

        if (result.Availability.Provider == PerceptionExecutionProvider.Cpu)
        {
            Assert.False(string.IsNullOrWhiteSpace(result.Availability.FallbackReason));
            Assert.Contains(
                log.Entries,
                entry => entry.EventName == "perception.provider.fallback");
        }
    }

    [ModelFilesFact]
    public async Task A_following_camera_with_the_fixture_frame_gets_an_observation_at_the_15Hz_schedule()
    {
        var loadLog = new PerceptionRecordingLog();
        var loaded = PerceptionModelLoader.Load(ModelsDirectory, loadLog, new PerceptionOptions());
        Assert.True(loaded.Availability.IsReady, loaded.Availability.Message);
        var counting = new CountingPerceptionModelSet(loaded.Models!);
        var log = new PerceptionRecordingLog();
        var clock = new ManualTickClock();
        using var engine = new PerceptionEngine(
            new PerceptionOptions(),
            log,
            () => new PerceptionModelLoadResult(counting, loaded.Availability),
            clock.GetTicks);
        await engine.Warmup.WaitAsync(TimeSpan.FromSeconds(5));

        using var following = new PreviewFrameTap("cam-1");
        using var nonFollowing = new PreviewFrameTap("cam-2");
        engine.StartFollowing(following);

        // Eight frames: frames 0..6 exercise two detector cycles (0,3,6) and four pose frames
        // (0,2,4,6); frame 7 is a skip frame whose take proves frame 6 finished and stored.
        for (var index = 0; index < 8; index++)
        {
            var beforeTaken = following.TakenFrames;
            using var frame = PersonFixtureFrame.Create(clock.Now);
            following.Publish(frame);
            await PerceptionFixtures.WaitUntilAsync(
                () => following.TakenFrames > beforeTaken,
                TimeSpan.FromSeconds(10),
                $"real-model frame {index}");
        }

        using var otherFrame = PersonFixtureFrame.Create(clock.Now);
        nonFollowing.Publish(otherFrame);

        Assert.Equal(3, counting.DetectCalls);
        Assert.Equal(4, counting.PoseCalls);
        Assert.Equal(0, nonFollowing.TakenFrames);

        var observations = engine.LatestObservations("cam-1");
        Assert.NotNull(observations);
        var observation = Assert.Single(observations!);
        _output.WriteLine(
            $"Observation: box={observation.Box} centre=({observation.CentreX:F1},{observation.CentreY:F1}) " +
            $"eye={observation.EyeLineY:F1} height={observation.Height:F1} conf={observation.Confidence:F3} " +
            $"keypoints={observation.Keypoints.Count}");

        Assert.InRange(observation.Box.Left, 0, 640);
        Assert.InRange(observation.Box.Top, 0, 360);
        Assert.InRange(observation.Box.Right, 0, 640);
        Assert.InRange(observation.Box.Bottom, 0, 360);
        Assert.True(observation.Height > 120, $"person height {observation.Height:F1} looks too small");
        Assert.InRange(observation.CentreX, 240, 400);
        Assert.InRange(observation.Confidence, 0.5, 1.0);
        Assert.Equal(17, observation.Keypoints.Count);
        Assert.InRange(observation.EyeLineY, observation.Box.Top, observation.Box.Top + 0.45 * observation.Height);
        Assert.Equal(observation.CentreX, observation.ToTargetObservation().CentreX, 6);
        Assert.Null(engine.LatestObservations("cam-2"));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (ShoresVid.slnx) above the test output.");
    }
}

/// <summary>
/// Runs only when both checked-in model files exist on disk. xUnit reads Skip at discovery, so the
/// reason names the searched folder in the test output.
/// </summary>
internal sealed class ModelFilesFactAttribute : FactAttribute
{
    public ModelFilesFactAttribute()
    {
        var directory = Path.Combine(FindRepositoryRoot(), "src", "ShoresVid.App", "Models");
        var missing = new[] { PerceptionModelFiles.DetectorFile, PerceptionModelFiles.PoseFile }
            .Where(file => !File.Exists(Path.Combine(directory, file)))
            .ToArray();
        if (missing.Length > 0)
        {
            Skip =
                $"Model file(s) {string.Join(", ", missing)} are absent from '{directory}', so the " +
                "real ONNX check cannot run. No test downloads a model.";
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ShoresVid.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (ShoresVid.slnx) above the test output.");
    }
}
