namespace ShoresVid.Core.Perception;

/// <summary>One person detection decoded from the detector's [1,3549,85] output.</summary>
internal sealed record PersonDetection(PersonBox Box, double Confidence);

/// <summary>
/// YOLOX decode for the checked-in export: 3549 anchors over strides 8/16/32 (grids 52/26/13),
/// box terms tx,ty,tw,th, then objectness and 80 COCO class scores that have already been
/// sigmoided by the export. Class 0 is person; the score is objectness x person class.
/// </summary>
internal static class YoloXDecoder
{
    public const int AnchorCount = 3549;
    public const int RowLength = 85;
    public const int PersonClass = 0;
    public const float DefaultScoreThreshold = 0.35f;
    public const float DefaultIouThreshold = 0.45f;
    public const int DefaultMaxDetections = 8;

    private static readonly (int Stride, int Grid)[] Levels =
    [
        (8, 52),
        (16, 26),
        (32, 13),
    ];

    public static IReadOnlyList<PersonDetection> Decode(
        ReadOnlySpan<float> output,
        LetterboxTransform transform,
        float scoreThreshold = DefaultScoreThreshold,
        float iouThreshold = DefaultIouThreshold,
        int maxDetections = DefaultMaxDetections)
    {
        if (output.Length < AnchorCount * RowLength)
        {
            throw new ArgumentException(
                $"YOLOX output must hold {AnchorCount * RowLength} floats.", nameof(output));
        }

        var candidates = new List<PersonDetection>();
        var anchor = 0;

        foreach (var (stride, grid) in Levels)
        {
            for (var gy = 0; gy < grid; gy++)
            {
                for (var gx = 0; gx < grid; gx++, anchor++)
                {
                    var row = output.Slice(anchor * RowLength, RowLength);
                    var score = row[4] * row[5 + PersonClass];
                    if (!float.IsFinite(score) || score < scoreThreshold)
                    {
                        continue;
                    }

                    var cx = (row[0] + gx) * stride;
                    var cy = (row[1] + gy) * stride;
                    var w = MathF.Exp(row[2]) * stride;
                    var h = MathF.Exp(row[3]) * stride;
                    if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0 || h <= 0)
                    {
                        continue;
                    }

                    var (left, top) = transform.ToSource(cx - w / 2.0, cy - h / 2.0);
                    var (right, bottom) = transform.ToSource(cx + w / 2.0, cy + h / 2.0);
                    left = Math.Clamp(left, 0, transform.SourceWidth);
                    right = Math.Clamp(right, 0, transform.SourceWidth);
                    top = Math.Clamp(top, 0, transform.SourceHeight);
                    bottom = Math.Clamp(bottom, 0, transform.SourceHeight);
                    if (right - left <= 0 || bottom - top <= 0)
                    {
                        continue;
                    }

                    candidates.Add(new PersonDetection(
                        new PersonBox(left, top, right, bottom), score));
                }
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        candidates.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        var kept = new List<PersonDetection>(Math.Min(maxDetections, candidates.Count));

        foreach (var candidate in candidates)
        {
            var overlaps = false;
            foreach (var existing in kept)
            {
                if (IoU(candidate.Box, existing.Box) > iouThreshold)
                {
                    overlaps = true;
                    break;
                }
            }

            if (!overlaps)
            {
                kept.Add(candidate);
                if (kept.Count >= maxDetections)
                {
                    break;
                }
            }
        }

        return kept;
    }

    private static double IoU(PersonBox a, PersonBox b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        var intersection = Math.Max(0, right - left) * Math.Max(0, bottom - top);
        if (intersection <= 0)
        {
            return 0;
        }

        var union = a.Width * a.Height + b.Width * b.Height - intersection;
        return union <= 0 ? 0 : intersection / union;
    }
}

/// <summary>
/// RTMPose SimCC decode: the exported [1,17,384] and [1,17,512] logit distributions peak at twice
/// the crop coordinate; keypoints return in 640x360 frame pixels. Confidence is the lower of the
/// two axis peak logits clamped to 0..1, matching how the mmpose SimCC label reports keypoint
/// maxima without turning a sharp distribution into a tiny softmax probability.
/// </summary>
internal static class SimCCDecoder
{
    public const int JointCount = 17;
    public const int XBins = 384;
    public const int YBins = 512;
    public const double SplitRatio = 2.0;

    public static PoseKeypoint[] Decode(
        ReadOnlySpan<float> simccX,
        ReadOnlySpan<float> simccY,
        PoseTransform transform)
    {
        if (simccX.Length < JointCount * XBins)
        {
            throw new ArgumentException($"simcc_x must hold {JointCount * XBins} floats.", nameof(simccX));
        }

        if (simccY.Length < JointCount * YBins)
        {
            throw new ArgumentException($"simcc_y must hold {JointCount * YBins} floats.", nameof(simccY));
        }

        var keypoints = new PoseKeypoint[JointCount];
        for (var joint = 0; joint < JointCount; joint++)
        {
            var xRow = simccX.Slice(joint * XBins, XBins);
            var yRow = simccY.Slice(joint * YBins, YBins);
            var xIndex = ArgMax(xRow, out var xPeak);
            var yIndex = ArgMax(yRow, out var yPeak);
            var (frameX, frameY) = transform.ToFrame(xIndex / SplitRatio, yIndex / SplitRatio);
            keypoints[joint] = new PoseKeypoint(
                frameX,
                frameY,
                Math.Clamp(Math.Min(xPeak, yPeak), 0.0, 1.0));
        }

        return keypoints;
    }

    private static int ArgMax(ReadOnlySpan<float> values, out float peak)
    {
        var best = 0;
        peak = values[0];
        for (var i = 1; i < values.Length; i++)
        {
            if (values[i] > peak)
            {
                peak = values[i];
                best = i;
            }
        }

        return best;
    }
}
