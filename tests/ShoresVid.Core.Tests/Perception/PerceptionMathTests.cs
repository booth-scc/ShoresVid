using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Tests.Perception;

/// <summary>
/// Deterministic preprocessing and decode fixture tests. They pin the grid maths the real ONNX
/// models rely on without needing a GPU, a camera or a downloaded model.
/// </summary>
public class PerceptionMathTests
{
    private const int FrameWidth = 640;
    private const int FrameHeight = 360;
    private const int FrameStride = FrameWidth * 4;
    private static readonly int[] DetectorShape = [3, 416, 416];
    private static readonly int[] PoseShape = [3, 256, 192];

    private static PreviewFrame SolidFrame(byte b, byte g, byte r, NdiFourCC fourCC = NdiFourCC.Bgra)
    {
        var bytes = new byte[FrameStride * FrameHeight];
        for (var offset = 0; offset < bytes.Length; offset += 4)
        {
            bytes[offset] = b;
            bytes[offset + 1] = g;
            bytes[offset + 2] = r;
            bytes[offset + 3] = 0xFF;
        }

        return PreviewFrame.Copy(
            FrameWidth, FrameHeight, FrameStride, fourCC, bytes, arrivalTicks: 1);
    }

    [Fact]
    public void Detector_preprocess_letterboxes_and_pads_640x360_bgr_0_255_into_416x416()
    {
        using var frame = SolidFrame(b: 10, g: 20, r: 30);
        var input = new float[DetectorShape[0] * DetectorShape[1] * DetectorShape[2]];

        var ok = DetectionPreprocessor.TryPrepare(frame, input, out var transform, out var error);

        Assert.True(ok, error);
        Assert.Equal(0.65, transform.Scale, 9);
        Assert.Equal(416, transform.ResizedWidth);
        Assert.Equal(234, transform.ResizedHeight);
        Assert.Equal(0, transform.PadLeft);
        Assert.Equal(91, transform.PadTop);

        const int plane = 416 * 416;
        // Row 0 and row 90 are padding; rows 91..324 are image; rows 325..415 are padding.
        Assert.Equal(114f, input[0]);
        Assert.Equal(114f, input[plane + 0]);
        Assert.Equal(114f, input[2 * plane + 0]);

        var imageIndex = 91 * 416;
        Assert.Equal(10f, input[imageIndex]);
        Assert.Equal(20f, input[plane + imageIndex]);
        Assert.Equal(30f, input[2 * plane + imageIndex]);

        var lastImageRow = 324 * 416 + 415;
        Assert.Equal(10f, input[lastImageRow]);
        Assert.Equal(20f, input[plane + lastImageRow]);
        Assert.Equal(30f, input[2 * plane + lastImageRow]);

        var firstPadAfter = 325 * 416;
        Assert.Equal(114f, input[firstPadAfter]);
        Assert.Equal(114f, input[plane + firstPadAfter]);
        Assert.Equal(114f, input[2 * plane + firstPadAfter]);
    }

    [Fact]
    public void Detector_preprocess_accepts_bgrx_and_refuses_unsupported_geometry_and_format()
    {
        using var bgrx = SolidFrame(1, 2, 3, NdiFourCC.Bgrx);
        var input = new float[3 * 416 * 416];
        Assert.True(DetectionPreprocessor.TryPrepare(bgrx, input, out _, out var bgrxError), bgrxError);
        Assert.Equal(1f, input[(91 * 416)]);
        Assert.Equal(2f, input[(416 * 416) + (91 * 416)]);
        Assert.Equal(3f, input[(2 * 416 * 416) + (91 * 416)]);

        using var odd = PreviewFrame.Copy(320, 180, 320 * 4, NdiFourCC.Bgra, new byte[320 * 4 * 180], 1);
        Assert.False(DetectionPreprocessor.TryPrepare(odd, input, out _, out var error));
        Assert.Contains("640x360", error);

        using var uyvy = PreviewFrame.Copy(640, 360, 640 * 2, NdiFourCC.Uyvy, new byte[640 * 2 * 360], 1);
        Assert.False(DetectionPreprocessor.TryPrepare(uyvy, input, out _, out var formatError));
        Assert.Contains("BGRA", formatError);
    }

    [Fact]
    public void Pose_preprocess_expands_to_the_pose_aspect_and_normalises_rgb_imagenet()
    {
        using var frame = SolidFrame(b: 10, g: 20, r: 30);
        var box = new PersonBox(200, 80, 320, 220);
        var input = new float[PoseShape[0] * PoseShape[1] * PoseShape[2]];

        var ok = PosePreprocessor.TryPrepare(frame, box, input, out var transform, out var error);

        Assert.True(ok, error);
        Assert.Equal(185, transform.CropLeft, 9);
        Assert.Equal(50, transform.CropTop, 9);
        Assert.Equal(150, transform.CropWidth, 9);
        Assert.Equal(200, transform.CropHeight, 9);

        const int plane = 256 * 192;
        var expectedR = (30f - 123.675f) / 58.395f;
        var expectedG = (20f - 116.28f) / 57.12f;
        var expectedB = (10f - 103.53f) / 57.375f;
        Assert.Equal(expectedR, input[0], 4);
        Assert.Equal(expectedG, input[plane], 4);
        Assert.Equal(expectedB, input[2 * plane], 4);
        Assert.Equal(expectedR, input[plane - 1], 4);
        Assert.Equal(expectedG, input[2 * plane - 1], 4);
        Assert.Equal(expectedB, input[3 * plane - 1], 4);
    }

    [Fact]
    public void YoloX_decode_uses_grid_strides_exp_and_returns_a_person_box_in_frame_pixels()
    {
        var raw = new float[3549 * 85];
        SetAnchor(
            raw,
            stride: 8,
            gridWidth: 52,
            gridX: 10,
            gridY: 20,
            tx: 0,
            ty: 0,
            widthInStrideUnits: 5,
            heightInStrideUnits: 10,
            objectness: 0.9f,
            personClass: 0.8f);

        // A second, overlapping, lower-score box must be suppressed by NMS.
        SetAnchor(
            raw,
            stride: 8,
            gridWidth: 52,
            gridX: 11,
            gridY: 20,
            tx: 0,
            ty: 0,
            widthInStrideUnits: 5,
            heightInStrideUnits: 10,
            objectness: 0.5f,
            personClass: 0.8f);

        var transform = new LetterboxTransform(
            Scale: 0.65, PadLeft: 0, PadTop: 91, ResizedWidth: 416, ResizedHeight: 234,
            SourceWidth: 640, SourceHeight: 360);

        var detections = YoloXDecoder.Decode(raw, transform);

        var detection = Assert.Single(detections);
        Assert.Equal(0.72, detection.Confidence, 4);
        Assert.Equal(92.307692, detection.Box.Left, 4);
        Assert.Equal(44.615385, detection.Box.Top, 4);
        Assert.Equal(153.846154, detection.Box.Right, 4);
        Assert.Equal(167.692308, detection.Box.Bottom, 4);
    }

    [Fact]
    public void YoloX_decode_ignores_low_scores_and_non_person_classes()
    {
        var raw = new float[3549 * 85];
        SetAnchor(raw, 8, 52, 10, 20, 0, 0, 5, 10, objectness: 0.2f, personClass: 0.9f);
        SetAnchor(raw, 8, 52, 30, 20, 0, 0, 5, 10, objectness: 0.9f, personClass: 0.1f, classIndex: 2);
        var transform = new LetterboxTransform(0.65, 0, 91, 416, 234, 640, 360);

        Assert.Empty(YoloXDecoder.Decode(raw, transform));
    }

    [Fact]
    public void SimCC_decode_takes_argmax_per_joint_and_maps_crop_coordinates_to_the_frame()
    {
        var simccX = new float[17 * 384];
        var simccY = new float[17 * 512];
        for (var joint = 0; joint < 17; joint++)
        {
            simccX.AsSpan(joint * 384, 384).Fill(-10f);
            simccY.AsSpan(joint * 512, 512).Fill(-10f);
            // Crop pixel (96, 128) -> SimCC bin 192 and 256.
            simccX[joint * 384 + 192] = 12f;
            simccY[joint * 512 + 256] = 12f;
        }

        var transform = new PoseTransform(
            CropLeft: 185, CropTop: 50, CropWidth: 150, CropHeight: 200,
            OutputWidth: 192, OutputHeight: 256);

        var keypoints = SimCCDecoder.Decode(simccX, simccY, transform);

        Assert.Equal(17, keypoints.Length);
        Assert.All(keypoints, keypoint =>
        {
            Assert.Equal(260, keypoint.X, 6); // 185 + 96 * 150 / 192
            Assert.Equal(150, keypoint.Y, 6); // 50 + 128 * 200 / 256
            Assert.InRange(keypoint.Confidence, 0.5, 1.0);
        });
    }

    [Fact]
    public void Observation_uses_confident_eye_keypoints_then_falls_back_when_the_crop_has_no_pose()
    {
        var box = new PersonBox(100, 50, 200, 250);
        var keypoints = new PoseKeypoint[17];
        Array.Fill(keypoints, new PoseKeypoint(150, 120, 0.1));
        keypoints[0] = new PoseKeypoint(150, 100, 0.9); // nose
        keypoints[1] = new PoseKeypoint(145, 90, 0.9);  // left eye
        keypoints[2] = new PoseKeypoint(155, 94, 0.8);  // right eye

        var withPose = new PersonObservation(box, 0.88, keypoints);
        Assert.Equal(150, withPose.CentreX, 6);
        Assert.Equal(150, withPose.CentreY, 6);
        Assert.Equal(200, withPose.Height, 6);
        Assert.Equal(92, withPose.EyeLineY, 6);
        Assert.Equal(0.88, withPose.Confidence, 6);
        Assert.Equal(17, withPose.Keypoints.Count);

        var target = withPose.ToTargetObservation();
        Assert.Equal(withPose.CentreX, target.CentreX);
        Assert.Equal(box.Top, target.TopY);
        Assert.Equal(box.Bottom, target.BottomY);
        Assert.Equal(92, target.EyeLineY, 6);
        Assert.Equal(0.88, target.Confidence);

        var noPose = new PersonObservation(box, 0.75, []);
        Assert.Equal(50 + 0.10 * 200, noPose.EyeLineY, 6);
        Assert.Equal(50 + 0.10 * 200, noPose.ToTargetObservation().EyeLineY, 6);
    }

    [Fact]
    public void Observation_uses_the_nose_when_eyes_are_not_confident()
    {
        var box = new PersonBox(100, 50, 200, 250);
        var keypoints = new PoseKeypoint[17];
        Array.Fill(keypoints, new PoseKeypoint(150, 120, 0.1));
        keypoints[0] = new PoseKeypoint(150, 101, 0.9);

        var observation = new PersonObservation(box, 0.8, keypoints);

        Assert.Equal(101, observation.EyeLineY, 6);
    }

    private static void SetAnchor(
        float[] raw,
        int stride,
        int gridWidth,
        int gridX,
        int gridY,
        float tx,
        float ty,
        float widthInStrideUnits,
        float heightInStrideUnits,
        float objectness,
        float personClass,
        int classIndex = 0)
    {
        var offset = stride == 8 ? 0 : stride == 16 ? 52 * 52 : 52 * 52 + 26 * 26;
        var anchor = offset + gridY * gridWidth + gridX;
        var row = raw.AsSpan(anchor * 85, 85);
        row[0] = tx;
        row[1] = ty;
        row[2] = MathF.Log(widthInStrideUnits);
        row[3] = MathF.Log(heightInStrideUnits);
        row[4] = objectness;
        row[5 + classIndex] = personClass;
    }
}
