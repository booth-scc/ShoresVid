using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// The pipeline schedule and observation conversion are deterministic with a fake model set that
/// returns tensors in the real export's shapes. The real models are exercised separately on disk.
/// </summary>
public class PerceptionPipelineTests
{
    private const int FrameWidth = 640;
    private const int FrameHeight = 360;
    private const int FrameStride = FrameWidth * 4;

    [Fact]
    public void A_following_camera_runs_detector_every_third_frame_and_pose_every_second_frame()
    {
        var detection = DetectionOutputForFrameBox(new PersonBox(200, 60, 440, 340), confidence: 0.81f);
        var pose = SimCCPeak(cropX: 96, cropY: 128);
        var models = new FakePerceptionModelSet
        {
            DetectHandler = _ => detection,
            PoseHandler = _ => pose,
        };
        var pipeline = new PerceptionPipeline(models, new PerceptionOptions(), new PerceptionRecordingLog());
        using var frame = SolidFrame();

        var results = new List<PerceptionFrameResult>();
        for (var i = 0; i < 7; i++)
        {
            results.Add(pipeline.ProcessFrame(frame));
        }

        // Detector every third frame: 0, 3, 6. Pose every second frame: 0, 2, 4, 6.
        Assert.Equal(3, models.DetectCalls);
        Assert.Equal(4, models.PoseCalls);
        Assert.Equal([true, false, true, false, true, false, true], results.Select(result => result.Updated));

        foreach (var index in new[] { 0, 2, 4, 6 })
        {
            var observation = Assert.Single(results[index].Observations);
            Assert.Equal(0.81, observation.Confidence, 4);
            Assert.InRange(observation.Box.Left, 199.9, 200.1);
            Assert.InRange(observation.Box.Top, 59.9, 60.1);
            Assert.InRange(observation.Box.Right, 439.9, 440.1);
            Assert.InRange(observation.Box.Bottom, 339.9, 340.1);
            Assert.InRange(observation.CentreX, 319.9, 320.1);
            Assert.Equal(280, observation.Height, 1);
            Assert.Equal(17, observation.Keypoints.Count);
            Assert.Equal(observation.CentreX, observation.ToTargetObservation().CentreX, 6);
        }
    }

    [Fact]
    public void A_following_frame_with_no_detected_person_is_an_updated_empty_observation_not_a_missed_update()
    {
        var models = new FakePerceptionModelSet
        {
            DetectHandler = _ => new float[YoloXDecoder.AnchorCount * YoloXDecoder.RowLength],
            PoseHandler = _ => throw new InvalidOperationException("pose must not run with no person crop"),
        };
        var pipeline = new PerceptionPipeline(models, new PerceptionOptions(), new PerceptionRecordingLog());
        using var frame = SolidFrame();

        var first = pipeline.ProcessFrame(frame);
        var second = pipeline.ProcessFrame(frame); // frame 1: neither detector nor pose
        var third = pipeline.ProcessFrame(frame);  // frame 2: pose frame, still no person

        Assert.True(first.Updated);
        Assert.Empty(first.Observations);
        Assert.False(second.Updated);
        Assert.True(third.Updated);
        Assert.Empty(third.Observations);
        Assert.Equal(1, models.DetectCalls);
        Assert.Equal(0, models.PoseCalls);
    }

    [Fact]
    public void An_unsupported_frame_geometry_or_format_yields_no_observation_and_runs_no_inference()
    {
        var models = new FakePerceptionModelSet
        {
            DetectHandler = _ => throw new InvalidOperationException("must not run"),
            PoseHandler = _ => throw new InvalidOperationException("must not run"),
        };
        var log = new PerceptionRecordingLog();
        var pipeline = new PerceptionPipeline(models, new PerceptionOptions(), log);
        using var small = PreviewFrame.Copy(320, 180, 320 * 4, NdiFourCC.Bgra, new byte[320 * 4 * 180], 1);
        using var uyvy = PreviewFrame.Copy(640, 360, 640 * 2, NdiFourCC.Uyvy, new byte[640 * 2 * 360], 1);

        var smallResult = pipeline.ProcessFrame(small);
        var uyvyResult = pipeline.ProcessFrame(uyvy);

        Assert.False(smallResult.Updated);
        Assert.Empty(smallResult.Observations);
        Assert.False(uyvyResult.Updated);
        Assert.Equal(0, models.DetectCalls);
        Assert.Equal(0, models.PoseCalls);
        var warning = Assert.Single(log.Entries, entry => entry.EventName == "perception.frame.unsupported");
        Assert.Contains("640x360", warning.Message);
    }

    private static PreviewFrame SolidFrame()
    {
        var bytes = new byte[FrameStride * FrameHeight];
        for (var offset = 0; offset < bytes.Length; offset += 4)
        {
            bytes[offset] = 40;
            bytes[offset + 1] = 80;
            bytes[offset + 2] = 120;
            bytes[offset + 3] = 0xFF;
        }

        return PreviewFrame.Copy(FrameWidth, FrameHeight, FrameStride, NdiFourCC.Bgra, bytes, 1);
    }

    /// <summary>Build the exported [3549,85] tensor that decodes back to the given frame box.</summary>
    private static float[] DetectionOutputForFrameBox(PersonBox box, float confidence)
    {
        const double scale = 416.0 / 640.0;
        const int padTop = 91;
        var inputLeft = box.Left * scale;
        var inputRight = box.Right * scale;
        var inputTop = box.Top * scale + padTop;
        var inputBottom = box.Bottom * scale + padTop;
        var cx = (inputLeft + inputRight) / 2.0;
        var cy = (inputTop + inputBottom) / 2.0;
        var w = inputRight - inputLeft;
        var h = inputBottom - inputTop;

        const int stride = 32;
        const int grid = 13;
        var gx = (int)Math.Floor(cx / stride);
        var gy = (int)Math.Floor(cy / stride);
        var anchor = 52 * 52 + 26 * 26 + gy * grid + gx;

        var raw = new float[YoloXDecoder.AnchorCount * YoloXDecoder.RowLength];
        var row = raw.AsSpan(anchor * YoloXDecoder.RowLength, YoloXDecoder.RowLength);
        row[0] = (float)(cx / stride - gx);
        row[1] = (float)(cy / stride - gy);
        row[2] = MathF.Log((float)(w / stride));
        row[3] = MathF.Log((float)(h / stride));
        row[4] = 1.0f;
        row[5] = confidence;
        return raw;
    }

    private static (float[] X, float[] Y) SimCCPeak(int cropX, int cropY)
    {
        var x = new float[17 * 384];
        var y = new float[17 * 512];
        for (var joint = 0; joint < 17; joint++)
        {
            x.AsSpan(joint * 384, 384).Fill(-10f);
            y.AsSpan(joint * 512, 512).Fill(-10f);
            x[joint * 384 + cropX * 2] = 12f;
            y[joint * 512 + cropY * 2] = 12f;
        }

        return (x, y);
    }
}
