using ShoresVid.Core.Logging;
using ShoresVid.Core.Previews;

namespace ShoresVid.Core.Perception;

/// <summary>What one frame produced: no update on a detector-only skip frame, or a fresh list.</summary>
internal sealed record PerceptionFrameResult(bool Updated, IReadOnlyList<PersonObservation> Observations)
{
    public static PerceptionFrameResult NoUpdate { get; } = new(false, []);
}

/// <summary>
/// One Camera's frame schedule and decode path. Detector every third frame (0,3,6...), pose on the
/// person crops every second frame (0,2,4...) using the latest detection box; observations update
/// on the pose frames, about 15 Hz for a 30 fps Preview. Non-following Cameras never get a pipeline.
/// </summary>
internal sealed class PerceptionPipeline
{
    public const int DetectorEveryNFrames = 3;
    public const int PoseEveryNFrames = 2;

    private readonly IPerceptionModelSet _models;
    private readonly PerceptionOptions _options;
    private readonly IAppLog _log;
    private readonly float[] _detectorInput = new float[DetectionPreprocessor.InputLength];
    private readonly float[] _poseInput = new float[PosePreprocessor.InputLength];
    private readonly List<PersonDetection> _lastDetections = [];
    private long _frameIndex;
    private bool _loggedUnsupportedFrame;

    public PerceptionPipeline(IPerceptionModelSet models, PerceptionOptions options, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);

        _models = models;
        _options = options;
        _log = log;
    }

    public PerceptionFrameResult ProcessFrame(PreviewFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!DetectionPreprocessor.TryValidateFrame(frame, out var geometryError))
        {
            if (!_loggedUnsupportedFrame)
            {
                _loggedUnsupportedFrame = true;
                _log.Warning(
                    "perception.frame.unsupported",
                    geometryError ?? "The Preview frame geometry is not usable for perception.",
                    ("geometry", $"{frame.Width}x{frame.Height}"),
                    ("fourcc", NdiVideoFormat.Tag(frame.FourCC)));
            }

            return PerceptionFrameResult.NoUpdate;
        }

        var index = _frameIndex++;
        var detect = index % DetectorEveryNFrames == 0;
        var pose = index % PoseEveryNFrames == 0;
        if (!detect && !pose)
        {
            return PerceptionFrameResult.NoUpdate;
        }

        if (detect)
        {
            if (!DetectionPreprocessor.TryPrepare(frame, _detectorInput, out var transform, out var error))
            {
                if (!_loggedUnsupportedFrame)
                {
                    _loggedUnsupportedFrame = true;
                    _log.Warning("perception.frame.unsupported", error ?? "Detector preprocess failed.");
                }

                return PerceptionFrameResult.NoUpdate;
            }

            var raw = _models.Detect(_detectorInput);
            _lastDetections.Clear();
            _lastDetections.AddRange(YoloXDecoder.Decode(
                raw,
                transform,
                _options.DetectionScoreThreshold,
                _options.DetectionIouThreshold,
                _options.MaxPeople));
        }

        if (!pose)
        {
            return PerceptionFrameResult.NoUpdate;
        }

        if (_lastDetections.Count == 0)
        {
            return new PerceptionFrameResult(true, []);
        }

        var observations = new List<PersonObservation>(_lastDetections.Count);
        foreach (var detection in _lastDetections)
        {
            IReadOnlyList<PoseKeypoint> keypoints = [];
            if (PosePreprocessor.TryPrepare(frame, detection.Box, _poseInput, out var poseTransform, out _))
            {
                var (simccX, simccY) = _models.EstimatePose(_poseInput);
                keypoints = SimCCDecoder.Decode(simccX, simccY, poseTransform);
            }

            observations.Add(new PersonObservation(detection.Box, detection.Confidence, keypoints));
        }

        return new PerceptionFrameResult(true, observations);
    }
}
