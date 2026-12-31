using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Perception;

/// <summary>A person's bounding box in 640x360 Preview pixels, top-left origin.</summary>
public readonly record struct PersonBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public double CentreX => (Left + Right) / 2.0;
    public double CentreY => (Top + Bottom) / 2.0;
}

/// <summary>One COCO-17 keypoint in 640x360 Preview pixels.</summary>
public readonly record struct PoseKeypoint(double X, double Y, double Confidence = 1.0);

/// <summary>
/// One person found in one Preview frame. The detector supplies the box and confidence; the pose
/// model supplies up to 17 COCO keypoints. The eye line comes from the confident eyes, then the
/// nose, and falls back to the same 10% head-top estimate <see cref="TargetObservation"/> uses
/// when a crop has no usable pose.
/// </summary>
public sealed record PersonObservation(
    PersonBox Box,
    double Confidence,
    IReadOnlyList<PoseKeypoint> Keypoints)
{
    /// <summary>
    /// The torso appearance histogram computed from the frame this observation came from, when
    /// perception supplies it. The identity tracker uses it to tell the bound person from a
    /// stranger while Lost, even when the steering loop has no frame pixels of its own.
    /// </summary>
    public SpatialHsvHistogram? Appearance { get; init; }
    public const int CocoKeypointCount = 17;
    public const int Nose = 0;
    public const int LeftEye = 1;
    public const int RightEye = 2;
    public const double DefaultKeypointConfidence = 0.3;

    public double CentreX => Box.CentreX;
    public double CentreY => Box.CentreY;
    public double Height => Box.Height;
    public double Top => Box.Top;
    public double Bottom => Box.Bottom;

    public double EyeLineY
    {
        get
        {
            if (Keypoints.Count >= CocoKeypointCount)
            {
                var left = Keypoints[LeftEye];
                var right = Keypoints[RightEye];
                var leftOk = left.Confidence >= DefaultKeypointConfidence;
                var rightOk = right.Confidence >= DefaultKeypointConfidence;
                if (leftOk && rightOk)
                {
                    return (left.Y + right.Y) / 2.0;
                }

                if (leftOk)
                {
                    return left.Y;
                }

                if (rightOk)
                {
                    return right.Y;
                }

                var nose = Keypoints[Nose];
                if (nose.Confidence >= DefaultKeypointConfidence)
                {
                    return nose.Y;
                }
            }

            return Box.Top + 0.10 * Box.Height;
        }
    }

    public TargetObservation ToTargetObservation() => new(
        CentreX,
        Box.Top,
        Box.Bottom,
        EyeLineY,
        Confidence);
}
