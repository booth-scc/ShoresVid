using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Follow;

/// <summary>
/// Identity tracking over the per-Camera person observations from perception. Pure: no NDI,
/// ONNX or Avalonia dependency and no wall clock; every update takes an explicit timestamp.
/// One tracker is stateful per Camera and feeds the bound person's observation to the Framing
/// controller, reporting Lost rather than guessing when the bound person is not in the Preview.
///
/// The bound identity is maintained by a constant-velocity Kalman filter and a Hungarian motion
/// assignment on IoU and centre distance. The 3x4 spatial HSV torso histogram is used only as a
/// tie-breaker when two boxes are within about 1.5 box heights, and to tell the bound person from
/// a stranger when Lost. A single ambiguous observation never switches identity: two consecutive
/// confident observations are required for a switch, and a different person is never adopted while
/// Lost. The track coasts on its prediction for up to one second, then reports Lost with no
/// observation to steer by until the same identity unambiguously reappears.
/// </summary>
public sealed class PersonTracker
{
    private const double UnassignableCost = 1000.0;
    private const double GalleryBlendWeight = 0.2;

    private readonly TrackerOptions _options;
    private readonly List<Track> _tracks = [];
    private int _nextTrackId = 1;
    private int _boundTrackId;
    private TrackerState _state = TrackerState.Unbound;

    private bool _hasPendingSwitch;
    private PersonBox _pendingSwitchBox;
    private SpatialHsvHistogram? _pendingSwitchHistogram;
    private int _pendingSwitchCount;

    public PersonTracker(TrackerOptions? options = null)
    {
        _options = options ?? new TrackerOptions();
    }

    public TrackerState State => _state;

    public int? BoundTrackId => _boundTrackId == 0 ? null : _boundTrackId;

    public TrackerUpdate Update(
        IReadOnlyList<PersonObservation>? observations,
        FramingPoint framingPoint,
        TimeSpan timestamp,
        ReadOnlySpan<byte> frameBgra = default,
        int frameStride = 0,
        int frameWidth = 0,
        int frameHeight = 0)
    {
        var candidates = Confident(observations, frameBgra, frameStride, frameWidth, frameHeight);

        if (_state == TrackerState.Unbound)
        {
            return Bind(candidates, framingPoint, timestamp);
        }

        if (_state == TrackerState.Lost)
        {
            return HandleLost(candidates, timestamp);
        }

        foreach (var track in _tracks)
        {
            track.PredictTo(timestamp);
        }

        var bound = FindBoundTrack();
        if (bound is null)
        {
            Reset();
            return new TrackerUpdate(TrackerState.Unbound, null, null);
        }

        var orderedTracks = new List<Track> { bound };
        foreach (var track in _tracks)
        {
            if (track.Id != bound.Id)
                orderedTracks.Add(track);
        }

        var assignments = Associate(orderedTracks, candidates);
        var boundCandidateIndex = assignments.Length > 0 ? assignments[0] : -1;
        var consumed = new bool[candidates.Count];
        var boundMeasured = false;
        var identitySwitched = false;

        if (boundCandidateIndex >= 0)
        {
            var candidate = candidates[boundCandidateIndex];
            consumed[boundCandidateIndex] = true;

            if (DiffersFromBound(bound, candidate))
            {
                RegisterPendingSwitch(candidate);
                if (_pendingSwitchCount >= Math.Max(1, _options.ConfirmationObservations))
                {
                    bound.ResetTo(candidate.Observation, candidate.Histogram, timestamp, _options, replaceGallery: true);
                    ClearPendingSwitch();
                    boundMeasured = true;
                    identitySwitched = true;
                }
                // Otherwise the single observation is not enough to switch identity; the bound
                // track keeps coasting on its prediction rather than following a stranger.
            }
            else
            {
                ClearPendingSwitch();
                bound.Measure(candidate.Observation, candidate.Histogram, timestamp, _options);
                boundMeasured = true;
            }
        }
        else
        {
            ClearPendingSwitch();
        }

        for (var i = 1; i < assignments.Length; i++)
        {
            var candidateIndex = assignments[i];
            if (candidateIndex < 0)
                continue;

            var candidate = candidates[candidateIndex];
            orderedTracks[i].Measure(candidate.Observation, candidate.Histogram, timestamp, _options);
            consumed[candidateIndex] = true;
        }

        for (var i = 0; i < candidates.Count; i++)
        {
            if (!consumed[i])
            {
                _tracks.Add(new Track(_nextTrackId++, candidates[i].Observation, candidates[i].Histogram, timestamp, _options));
            }
        }

        PruneSecondaryTracks(timestamp);

        if (boundMeasured)
        {
            var observation = candidates[boundCandidateIndex].Observation.ToTargetObservation();
            _state = TrackerState.Tracking;
            return new TrackerUpdate(
                TrackerState.Tracking,
                observation,
                bound.Id,
                IdentitySwitched: identitySwitched);
        }

        return CoastOrBecomeLost(bound, timestamp);
    }

    public void Reset()
    {
        _tracks.Clear();
        _nextTrackId = 1;
        _boundTrackId = 0;
        _state = TrackerState.Unbound;
        ClearPendingSwitch();
    }

    private TrackerUpdate HandleLost(IReadOnlyList<Candidate> candidates, TimeSpan timestamp)
    {
        var bound = FindBoundTrack();
        if (bound is null)
        {
            Reset();
            return new TrackerUpdate(TrackerState.Unbound, null, null);
        }

        if (candidates.Count == 0)
            return new TrackerUpdate(TrackerState.Lost, null, bound.Id);

        var completeCandidates = new List<Candidate>();
        foreach (var candidate in candidates)
        {
            if (candidate.Complete)
                completeCandidates.Add(candidate);
        }

        // A partial or edge view cannot be identified reliably; stay Lost rather than jumping.
        if (completeCandidates.Count == 0)
            return new TrackerUpdate(TrackerState.Lost, null, bound.Id, Ambiguous: true);

        if (bound.Gallery is null)
            return new TrackerUpdate(TrackerState.Lost, null, bound.Id, Ambiguous: true);

        var matches = new List<Candidate>();
        var hasCandidateWithoutAppearance = false;

        foreach (var candidate in completeCandidates)
        {
            if (candidate.Histogram is null)
            {
                hasCandidateWithoutAppearance = true;
                continue;
            }

            var distance = bound.Gallery.DistanceTo(candidate.Histogram);
            if (distance <= _options.SameIdentityHistogramDistance)
            {
                matches.Add(candidate);
            }
        }

        if (matches.Count == 1 && !hasCandidateWithoutAppearance)
        {
            var match = matches[0];
            bound.ResetTo(match.Observation, match.Histogram, timestamp, _options, replaceGallery: false);
            ClearPendingSwitch();
            _state = TrackerState.Tracking;
            return new TrackerUpdate(
                TrackerState.Tracking,
                match.Observation.ToTargetObservation(),
                bound.Id,
                Reacquired: true);
        }

        var ambiguous = matches.Count > 1 || hasCandidateWithoutAppearance;
        return new TrackerUpdate(TrackerState.Lost, null, bound.Id, Ambiguous: ambiguous);
    }

    private TrackerUpdate CoastOrBecomeLost(Track bound, TimeSpan timestamp)
    {
        var missingFor = timestamp - bound.LastObserved;
        if (missingFor < TimeSpan.Zero)
            missingFor = TimeSpan.Zero;

        if (missingFor <= _options.CoastDuration)
        {
            _state = TrackerState.Coasting;
            return new TrackerUpdate(
                TrackerState.Coasting,
                bound.PredictedObservation(),
                bound.Id);
        }

        _state = TrackerState.Lost;
        bound.ForgetVelocity();
        ClearPendingSwitch();
        PruneSecondaryTracks(timestamp, keepOnlyBound: true);
        return new TrackerUpdate(
            TrackerState.Lost,
            null,
            bound.Id,
            BecameLost: true);
    }

    private bool DiffersFromBound(Track bound, Candidate candidate)
    {
        if (bound.Gallery is null || candidate.Histogram is null)
            return false;

        return bound.Gallery.DistanceTo(candidate.Histogram) > _options.SameIdentityHistogramDistance;
    }

    private void RegisterPendingSwitch(Candidate candidate)
    {
        if (_hasPendingSwitch && IsSamePendingCandidate(candidate))
        {
            _pendingSwitchCount++;
            return;
        }

        _hasPendingSwitch = true;
        _pendingSwitchBox = candidate.Observation.Box;
        _pendingSwitchHistogram = candidate.Histogram;
        _pendingSwitchCount = 1;
    }

    private bool IsSamePendingCandidate(Candidate candidate)
    {
        var box = candidate.Observation.Box;
        var referenceHeight = Math.Max(1.0, (_pendingSwitchBox.Height + box.Height) / 2.0);
        var dx = _pendingSwitchBox.CentreX - box.CentreX;
        var dy = _pendingSwitchBox.CentreY - box.CentreY;
        var centreDistance = Math.Sqrt(dx * dx + dy * dy);
        if (centreDistance > 0.75 * referenceHeight)
            return false;

        if (_pendingSwitchHistogram is null || candidate.Histogram is null)
            return _pendingSwitchHistogram is null && candidate.Histogram is null;

        return _pendingSwitchHistogram.DistanceTo(candidate.Histogram) <=
               _options.SameIdentityHistogramDistance;
    }

    private void ClearPendingSwitch()
    {
        _hasPendingSwitch = false;
        _pendingSwitchBox = default;
        _pendingSwitchHistogram = null;
        _pendingSwitchCount = 0;
    }

    private TrackerUpdate Bind(
        IReadOnlyList<Candidate> candidates,
        FramingPoint framingPoint,
        TimeSpan timestamp)
    {
        Candidate? best = null;
        var bestDistance = double.PositiveInfinity;

        foreach (var candidate in candidates)
        {
            if (!candidate.Complete)
                continue;

            var distance = DistanceToFramingPoint(candidate.Observation, framingPoint);
            if (best is null || CompareBindCandidates(candidate, distance, best, bestDistance) < 0)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        if (best is null)
            return new TrackerUpdate(TrackerState.Unbound, null, null);

        var boundTrack = new Track(_nextTrackId++, best.Observation, best.Histogram, timestamp, _options);
        _tracks.Add(boundTrack);
        _boundTrackId = boundTrack.Id;

        foreach (var candidate in candidates)
        {
            if (ReferenceEquals(candidate, best))
                continue;

            _tracks.Add(new Track(_nextTrackId++, candidate.Observation, candidate.Histogram, timestamp, _options));
        }

        _state = TrackerState.Tracking;
        return new TrackerUpdate(
            TrackerState.Tracking,
            best.Observation.ToTargetObservation(),
            boundTrack.Id);
    }

    private int[] Associate(IReadOnlyList<Track> orderedTracks, IReadOnlyList<Candidate> candidates)
    {
        var rows = orderedTracks.Count;
        var cols = candidates.Count;
        var costs = new double[rows, cols];

        // Only boxes close to another box count as an ambiguous crossing where the torso
        // histogram may break the tie. Everywhere else the motion gate decides alone.
        var ambiguous = new bool[cols];
        for (var i = 0; i < cols; i++)
        {
            for (var j = 0; j < cols; j++)
            {
                if (i == j)
                    continue;

                var a = candidates[i].Observation.Box;
                var b = candidates[j].Observation.Box;
                var averageHeight = Math.Max(1.0, (a.Height + b.Height) / 2.0);
                var dx = a.CentreX - b.CentreX;
                var dy = a.CentreY - b.CentreY;
                if (Math.Sqrt(dx * dx + dy * dy) <= _options.AmbiguousProximityBoxHeights * averageHeight)
                {
                    ambiguous[i] = true;
                    break;
                }
            }
        }

        var appearanceUsable = new bool[rows];
        var appearanceDistances = new double[rows, cols];

        for (var row = 0; row < rows; row++)
        {
            var track = orderedTracks[row];
            if (track.Gallery is null)
                continue;

            var count = 0;
            var allHaveHistograms = true;
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;

            for (var col = 0; col < cols; col++)
            {
                if (!ambiguous[col])
                    continue;

                if (candidates[col].Histogram is null)
                {
                    allHaveHistograms = false;
                    continue;
                }

                var distance = track.Gallery.DistanceTo(candidates[col].Histogram!);
                appearanceDistances[row, col] = distance;
                count++;
                min = Math.Min(min, distance);
                max = Math.Max(max, distance);
            }

            appearanceUsable[row] = allHaveHistograms &&
                                    count >= 2 &&
                                    max - min >= _options.AppearanceDecisiveMargin;
        }

        for (var row = 0; row < rows; row++)
        {
            var track = orderedTracks[row];
            for (var col = 0; col < cols; col++)
            {
                var motionCost = MotionCost(track, candidates[col].Observation.Box);
                if (motionCost >= UnassignableCost * 0.5)
                {
                    costs[row, col] = UnassignableCost;
                    continue;
                }

                if (appearanceUsable[row] &&
                    ambiguous[col] &&
                    candidates[col].Histogram is not null)
                {
                    var appearance = appearanceDistances[row, col];
                    var motionWeight = 1.0 - _options.AppearanceWeight;
                    costs[row, col] = motionWeight * motionCost + _options.AppearanceWeight * appearance;
                }
                else
                {
                    costs[row, col] = motionCost;
                }
            }
        }

        return HungarianAssignment.Solve(costs, UnassignableCost);
    }

    private double MotionCost(Track track, PersonBox box)
    {
        var predicted = track.PredictedBox;
        var scale = Math.Max(1.0, (predicted.Height + box.Height) / 2.0);
        var dx = predicted.CentreX - box.CentreX;
        var dy = predicted.CentreY - box.CentreY;
        var centreDistance = Math.Sqrt(dx * dx + dy * dy);

        var gateDistance = _options.AssociationCentreDistanceBoxHeights * scale;
        if (centreDistance > gateDistance)
            return UnassignableCost;

        var iou = IntersectionOverUnion(predicted, box);
        var distanceCost = Math.Min(1.0, centreDistance / gateDistance);
        var weightSum = _options.AssociationIouWeight + _options.AssociationCentreWeight;
        if (weightSum <= 0)
            weightSum = 1.0;

        var cost = (_options.AssociationIouWeight * (1.0 - iou) +
                    _options.AssociationCentreWeight * distanceCost) / weightSum;
        return cost > _options.AssociationMaxCost ? UnassignableCost : cost;
    }

    private void PruneSecondaryTracks(TimeSpan timestamp, bool keepOnlyBound = false)
    {
        for (var i = _tracks.Count - 1; i >= 0; i--)
        {
            var track = _tracks[i];
            if (track.Id == _boundTrackId)
                continue;

            if (keepOnlyBound || timestamp - track.LastObserved > _options.SecondaryTrackRetention)
                _tracks.RemoveAt(i);
        }
    }

    private Track? FindBoundTrack()
    {
        foreach (var track in _tracks)
        {
            if (track.Id == _boundTrackId)
                return track;
        }

        return null;
    }

    private List<Candidate> Confident(
        IReadOnlyList<PersonObservation>? observations,
        ReadOnlySpan<byte> frameBgra,
        int frameStride,
        int frameWidth,
        int frameHeight)
    {
        var candidates = new List<Candidate>();
        if (observations is null)
            return candidates;

        var width = frameWidth > 0 ? frameWidth : _options.FrameWidth;
        var height = frameHeight > 0 ? frameHeight : _options.FrameHeight;
        var stride = frameStride > 0 ? frameStride : width * 4;
        var hasFrame = !frameBgra.IsEmpty;

        for (var i = 0; i < observations.Count; i++)
        {
            var observation = observations[i];
            if (observation is null)
                continue;

            var box = observation.Box;
            if (!IsValid(box) ||
                !double.IsFinite(observation.Confidence) ||
                observation.Confidence < _options.MinConfidence)
            {
                continue;
            }

            var histogram = hasFrame
                ? SpatialHsvHistogram.Compute(frameBgra, stride, width, height, box, _options)
                : observation.Appearance;
            candidates.Add(new Candidate(observation, IsComplete(box), histogram));
        }

        candidates.Sort(CompareCandidates);
        return candidates;
    }

    private static int CompareCandidates(Candidate a, Candidate b)
    {
        var boxA = a.Observation.Box;
        var boxB = b.Observation.Box;
        var result = boxA.CentreX.CompareTo(boxB.CentreX);
        if (result != 0) return result;
        result = boxA.CentreY.CompareTo(boxB.CentreY);
        if (result != 0) return result;
        result = boxA.Width.CompareTo(boxB.Width);
        if (result != 0) return result;
        result = boxA.Height.CompareTo(boxB.Height);
        if (result != 0) return result;
        result = b.Observation.Confidence.CompareTo(a.Observation.Confidence);
        if (result != 0) return result;
        result = boxA.Left.CompareTo(boxB.Left);
        if (result != 0) return result;
        return boxA.Top.CompareTo(boxB.Top);
    }

    private static double DistanceToFramingPoint(PersonObservation observation, FramingPoint framingPoint)
    {
        var dx = observation.CentreX - framingPoint.X;
        var dy = observation.EyeLineY - framingPoint.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static int CompareBindCandidates(
        Candidate candidate,
        double distance,
        Candidate best,
        double bestDistance)
    {
        if (distance < bestDistance - 1e-9) return -1;
        if (distance > bestDistance + 1e-9) return 1;

        var result = best.Observation.Confidence.CompareTo(candidate.Observation.Confidence);
        if (result != 0) return result;

        return CompareCandidates(candidate, best);
    }

    private static bool IsValid(PersonBox box) =>
        double.IsFinite(box.Left) &&
        double.IsFinite(box.Top) &&
        double.IsFinite(box.Right) &&
        double.IsFinite(box.Bottom) &&
        box.Width > 0 &&
        box.Height > 0;

    private bool IsComplete(PersonBox box)
    {
        var margin = _options.EdgeMarginPixels;
        return box.Height >= _options.MinPersonHeightPixels &&
               box.Left >= margin &&
               box.Top >= margin &&
               box.Right <= _options.FrameWidth - margin &&
               box.Bottom <= _options.FrameHeight - margin;
    }

    private static double IntersectionOverUnion(PersonBox a, PersonBox b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        var intersection = Math.Max(0.0, right - left) * Math.Max(0.0, bottom - top);
        if (intersection <= 0)
            return 0.0;

        var union = a.Width * a.Height + b.Width * b.Height - intersection;
        return union <= 0 ? 0.0 : intersection / union;
    }

    private sealed record Candidate(
        PersonObservation Observation,
        bool Complete,
        SpatialHsvHistogram? Histogram);

    private sealed class Track
    {
        private ConstantVelocityKalman _filter;
        private double _eyeOffsetFraction;
        private double _lastConfidence;

        public Track(
            int id,
            PersonObservation observation,
            SpatialHsvHistogram? histogram,
            TimeSpan timestamp,
            TrackerOptions options)
        {
            Id = id;
            _filter = new ConstantVelocityKalman(observation.Box, options);
            _eyeOffsetFraction = EyeFraction(observation);
            _lastConfidence = observation.Confidence;
            Gallery = histogram;
            LastTimestamp = timestamp;
            LastObserved = timestamp;
        }

        public int Id { get; }
        public TimeSpan LastTimestamp { get; private set; }
        public TimeSpan LastObserved { get; private set; }
        public SpatialHsvHistogram? Gallery { get; private set; }
        public PersonBox PredictedBox => _filter.PredictedBox;

        public void PredictTo(TimeSpan timestamp)
        {
            if (timestamp <= LastTimestamp)
                return;

            var dt = (timestamp - LastTimestamp).TotalSeconds;
            _filter.Predict(dt);
            LastTimestamp = timestamp;
        }

        public void Measure(
            PersonObservation observation,
            SpatialHsvHistogram? histogram,
            TimeSpan timestamp,
            TrackerOptions options)
        {
            _filter.Update(observation.Box);
            _eyeOffsetFraction = EyeFraction(observation);
            _lastConfidence = observation.Confidence;
            LastObserved = timestamp;
            UpdateGallery(histogram, options);
        }

        public void ResetTo(
            PersonObservation observation,
            SpatialHsvHistogram? histogram,
            TimeSpan timestamp,
            TrackerOptions options,
            bool replaceGallery)
        {
            _filter = new ConstantVelocityKalman(observation.Box, options);
            _eyeOffsetFraction = EyeFraction(observation);
            _lastConfidence = observation.Confidence;
            LastTimestamp = timestamp;
            LastObserved = timestamp;
            if (replaceGallery)
            {
                Gallery = histogram;
            }
            else
            {
                UpdateGallery(histogram, options);
            }
        }

        public void ForgetVelocity()
        {
            _filter.ForgetVelocity();
        }

        public TargetObservation PredictedObservation()
        {
            var box = _filter.PredictedBox;
            var eyeY = box.Top + _eyeOffsetFraction * box.Height;
            return new TargetObservation(
                box.CentreX,
                box.Top,
                box.Bottom,
                eyeY,
                _lastConfidence);
        }

        private void UpdateGallery(SpatialHsvHistogram? histogram, TrackerOptions options)
        {
            if (histogram is null)
                return;

            if (Gallery is null)
            {
                Gallery = histogram;
                return;
            }

            if (Gallery.DistanceTo(histogram) <= options.SameIdentityHistogramDistance)
            {
                Gallery = Gallery.BlendWith(histogram, GalleryBlendWeight);
            }
        }

        private static double EyeFraction(PersonObservation observation)
        {
            var box = observation.Box;
            if (box.Height <= 0)
                return 0.10;

            var fraction = (observation.EyeLineY - box.Top) / box.Height;
            return Math.Clamp(fraction, 0.0, 1.0);
        }
    }
}
