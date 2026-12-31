using ShoresVid.Core.Logging;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// The engine's threading seam: pre-warm on a background thread, one worker per following Camera,
/// non-blocking observation reads, staleness, and faults that are logged but never crash or hang.
/// </summary>
public class PerceptionEngineTests
{
    [Fact]
    public async Task Open_returns_before_prewarm_finishes_and_prewarm_runs_off_the_calling_thread()
    {
        using var gate = new ManualResetEventSlim(false);
        using var entered = new ManualResetEventSlim(false);
        var log = new PerceptionRecordingLog();
        var fake = new FakePerceptionModelSet();
        var callerThread = Environment.CurrentManagedThreadId;
        var loaderThread = -1;
        var loaderWasBackground = false;
        PerceptionEngine? engine = null;

        try
        {
            engine = new PerceptionEngine(
                new PerceptionOptions(),
                log,
                () =>
                {
                    loaderThread = Environment.CurrentManagedThreadId;
                    loaderWasBackground = Thread.CurrentThread.IsBackground;
                    entered.Set();
                    Assert.True(gate.Wait(TimeSpan.FromSeconds(5)));
                    return new PerceptionModelLoadResult(
                        fake, PerceptionAvailability.Ready(PerceptionExecutionProvider.Cpu));
                });

            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)), "prewarm did not start");
            Assert.Equal(PerceptionStatus.WarmingUp, engine.Availability.Status);
            Assert.False(engine.Warmup.IsCompleted);
            Assert.NotEqual(callerThread, loaderThread);
            Assert.True(loaderWasBackground);

            gate.Set();
            var availability = await engine.Warmup.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(availability.IsReady);
            Assert.Equal(PerceptionStatus.Ready, engine.Availability.Status);
            Assert.Equal(PerceptionExecutionProvider.Cpu, engine.Availability.Provider);
            Assert.Contains(log.Entries, entry => entry.EventName == "perception.prewarm.begin");
            Assert.Contains(log.Entries, entry => entry.EventName == "perception.prewarm.end");
        }
        finally
        {
            gate.Set();
            engine?.Dispose();
        }

        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task A_following_camera_observes_from_its_tap_and_a_non_following_camera_runs_no_inference()
    {
        var fake = ReadyFake();
        var clock = new ManualTickClock();
        var (engine, log) = await ReadyEngineAsync(fake, clock);
        using var _engine = engine;
        using var cam1 = new PreviewFrameTap("cam-1");
        using var cam2 = new PreviewFrameTap("cam-2");
        using var frame1 = PerceptionFixtures.Frame(clock.Now);
        using var frame2 = PerceptionFixtures.Frame(clock.Now);

        engine.StartFollowing(cam1);

        Assert.Null(engine.LatestObservations("cam-1"));

        cam1.Publish(frame1);
        await PerceptionFixtures.WaitUntilAsync(
            () => engine.LatestObservations("cam-1") is not null, what: "cam-1 observation");

        var observation = Assert.Single(engine.LatestObservations("cam-1")!);
        Assert.InRange(observation.Box.Left, 199.9, 200.1);
        Assert.InRange(observation.CentreX, 319.9, 320.1);
        Assert.Equal(17, observation.Keypoints.Count);
        Assert.Equal(1, fake.DetectCalls);
        Assert.Equal(1, fake.PoseCalls);

        // cam-2 is not following: publishing its tap must not take the frame or run inference.
        cam2.Publish(frame2);
        Assert.Equal(0, cam2.TakenFrames);
        Assert.Null(engine.LatestObservations("cam-2"));
        Assert.Equal(1, fake.DetectCalls);
        Assert.Equal(1, fake.PoseCalls);

        engine.StartFollowing(cam2);
        await PerceptionFixtures.WaitUntilAsync(
            () => engine.LatestObservations("cam-2") is not null, what: "cam-2 observation");
        Assert.Single(engine.LatestObservations("cam-2")!);
        Assert.Equal(2, fake.DetectCalls);
        Assert.Equal(2, fake.PoseCalls);
    }

    [Fact]
    public async Task A_stale_frame_is_discarded_and_a_stale_observation_reads_as_no_observation()
    {
        var fake = ReadyFake();
        var clock = new ManualTickClock();
        var (engine, log) = await ReadyEngineAsync(fake, clock);
        using var _engine = engine;
        using var tap = new PreviewFrameTap("cam-1");
        engine.StartFollowing(tap);

        using (var stale = PerceptionFixtures.Frame(clock.Now - Ticks(TimeSpan.FromSeconds(3))))
        {
            tap.Publish(stale);
        }

        await PerceptionFixtures.WaitUntilAsync(
            () => log.Entries.Any(entry => entry.EventName == "perception.frame.stale"),
            what: "stale frame log");
        Assert.Null(engine.LatestObservations("cam-1"));
        Assert.Equal(0, fake.DetectCalls);

        using var fresh = PerceptionFixtures.Frame(clock.Now);
        tap.Publish(fresh);
        await PerceptionFixtures.WaitUntilAsync(
            () => engine.LatestObservations("cam-1") is not null, what: "fresh observation");
        Assert.Equal(1, fake.DetectCalls);

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(engine.LatestObservations("cam-1"));
    }

    [Fact]
    public async Task A_slow_frame_is_logged_and_reported_as_no_observation_without_blocking_reads()
    {
        using var started = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        var clock = new ManualTickClock();
        var fake = ReadyFake();
        fake.DetectHandler = _ =>
        {
            started.Set();
            Assert.True(gate.Wait(TimeSpan.FromSeconds(5)));
            clock.Advance(TimeSpan.FromMilliseconds(500));
            return PerceptionFixtures.DetectionOutputForFrameBox(PerceptionFixtures.PersonBox);
        };

        var (engine, log) = await ReadyEngineAsync(fake, clock);
        using var _engine = engine;
        using var tap = new PreviewFrameTap("cam-1");
        engine.StartFollowing(tap);
        using var frame = PerceptionFixtures.Frame(clock.Now);
        tap.Publish(frame);

        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(2)), "inference did not start");

            // The steering loop's read must return while the slow inference is still running.
            var read = Task.Run(() => engine.LatestObservations("cam-1"));
            var result = await read.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.Null(result);

            gate.Set();

            await PerceptionFixtures.WaitUntilAsync(
                () => log.Entries.Any(entry => entry.EventName == "perception.frame.slow"),
                what: "slow frame log");
            Assert.Null(engine.LatestObservations("cam-1"));
            var slow = Assert.Single(log.Entries, entry => entry.EventName == "perception.frame.slow");
            Assert.Equal(LogLevel.Warning, slow.Level);
            Assert.Equal("cam-1", slow.Fields!["camera"]);
            Assert.Contains("threshold-ms", slow.Fields.Keys);
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public async Task A_perception_fault_is_logged_once_and_recovery_continues_without_a_crash()
    {
        var clock = new ManualTickClock();
        var fake = ReadyFake();
        var attempts = 0;
        fake.DetectHandler = _ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("model exploded");
            }

            return PerceptionFixtures.DetectionOutputForFrameBox(PerceptionFixtures.PersonBox);
        };
        var (engine, log) = await ReadyEngineAsync(fake, clock);
        using var _engine = engine;
        using var tap = new PreviewFrameTap("cam-1");
        engine.StartFollowing(tap);

        using (var first = PerceptionFixtures.Frame(clock.Now))
        {
            tap.Publish(first);
        }

        await PerceptionFixtures.WaitUntilAsync(
            () => log.Entries.Any(entry => entry.EventName == "perception.fault"),
            what: "perception fault log");
        var fault = Assert.Single(log.Entries, entry => entry.EventName == "perception.fault");
        Assert.Equal(LogLevel.Error, fault.Level);
        Assert.Equal("cam-1", fault.Fields!["camera"]);
        Assert.Contains("model exploded", (string)fault.Fields["message"]!);
        Assert.Null(engine.LatestObservations("cam-1"));

        // Frames 1..4: frame 3 runs the detector successfully, frame 4 poses and produces an observation.
        for (var i = 0; i < 4; i++)
        {
            var beforeTaken = tap.TakenFrames;
            using var frame = PerceptionFixtures.Frame(clock.Now);
            tap.Publish(frame);
            await PerceptionFixtures.WaitUntilAsync(
                () => tap.TakenFrames > beforeTaken, what: $"frame taken {i + 1}");
        }

        await PerceptionFixtures.WaitUntilAsync(
            () => engine.LatestObservations("cam-1") is { Count: > 0 }, what: "recovered observation");
        Assert.Single(engine.LatestObservations("cam-1")!);
        Assert.Single(log.Entries, entry => entry.EventName == "perception.fault");
    }

    [Fact]
    public async Task Camera_status_reports_fault_and_recovery_and_observations_carry_appearance()
    {
        var clock = new ManualTickClock();
        var fake = ReadyFake();
        var attempts = 0;
        fake.DetectHandler = _ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                throw new InvalidOperationException("model exploded");
            }

            return PerceptionFixtures.DetectionOutputForFrameBox(PerceptionFixtures.PersonBox);
        };
        var (engine, log) = await ReadyEngineAsync(fake, clock);
        using var _engine = engine;
        using var tap = new PreviewFrameTap("cam-1");

        Assert.Equal(PerceptionCameraState.NotFollowing, engine.CameraStatus("cam-1").State);

        engine.StartFollowing(tap);
        Assert.Equal(PerceptionCameraState.Stale, engine.CameraStatus("cam-1").State);

        using (var first = PerceptionFixtures.Frame(clock.Now))
        {
            tap.Publish(first);
        }

        await PerceptionFixtures.WaitUntilAsync(
            () => engine.CameraStatus("cam-1").State == PerceptionCameraState.Faulted,
            what: "faulted status");
        var faulted = engine.CameraStatus("cam-1");
        Assert.Contains("model exploded", faulted.Reason);

        for (var i = 0; i < 4; i++)
        {
            var beforeTaken = tap.TakenFrames;
            using var frame = PerceptionFixtures.Frame(clock.Now);
            tap.Publish(frame);
            await PerceptionFixtures.WaitUntilAsync(
                () => tap.TakenFrames > beforeTaken, what: $"frame taken {i + 1}");
        }

        await PerceptionFixtures.WaitUntilAsync(
            () => engine.LatestObservations("cam-1") is { Count: > 0 }, what: "recovered observation");
        Assert.Equal(PerceptionCameraState.Fresh, engine.CameraStatus("cam-1").State);
        var observation = Assert.Single(engine.LatestObservations("cam-1")!);
        Assert.NotNull(observation.Appearance);

        engine.StopFollowing("cam-1");
        Assert.Equal(PerceptionCameraState.NotFollowing, engine.CameraStatus("cam-1").State);
    }

    [Fact]
    public async Task An_unavailable_engine_runs_no_inference_and_reports_no_observation()
    {
        var log = new PerceptionRecordingLog();
        using var engine = new PerceptionEngine(
            new PerceptionOptions(),
            log,
            () => new PerceptionModelLoadResult(
                null, PerceptionAvailability.ModelMissing("file.onnx", "C:\\models")));

        var availability = await engine.Warmup.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(PerceptionStatus.ModelMissing, availability.Status);
        Assert.Equal(PerceptionStatus.ModelMissing, engine.Availability.Status);

        using var tap = new PreviewFrameTap("cam-1");
        using var frame = PerceptionFixtures.Frame(1);
        engine.StartFollowing(tap);
        tap.Publish(frame);

        Assert.Null(engine.LatestObservations("cam-1"));
        Assert.Equal(0, tap.TakenFrames);
    }

    private static FakePerceptionModelSet ReadyFake()
    {
        var detection = PerceptionFixtures.DetectionOutputForFrameBox(PerceptionFixtures.PersonBox);
        var pose = PerceptionFixtures.SimCCPeak();
        return new FakePerceptionModelSet
        {
            DetectHandler = _ => detection,
            PoseHandler = _ => pose,
        };
    }

    private static async Task<(PerceptionEngine Engine, PerceptionRecordingLog Log)> ReadyEngineAsync(
        FakePerceptionModelSet fake,
        ManualTickClock clock)
    {
        var log = new PerceptionRecordingLog();
        var engine = new PerceptionEngine(
            new PerceptionOptions(),
            log,
            () => new PerceptionModelLoadResult(
                fake, PerceptionAvailability.Ready(PerceptionExecutionProvider.Cpu)),
            clock.GetTicks);
        await engine.Warmup.WaitAsync(TimeSpan.FromSeconds(2));
        return (engine, log);
    }

    private static long Ticks(TimeSpan span) =>
        (long)(span.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
}
