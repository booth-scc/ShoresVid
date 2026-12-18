namespace ShoresVid.Core.Follow;

/// <summary>
/// The ported Follow framing controller. Pure: no camera, no network, no UI. Feed it the person's
/// box from the Preview and a monotonic timestamp; it returns the pan/tilt/zoom it would command,
/// having applied the Dead zone, lead room, latency prediction, eased rate limiting and the camera's
/// travel limits.
///
/// One controller is stateful per Camera. Call <see cref="Step"/> at 10 Hz.
/// </summary>
public sealed class FramingController
{
    private readonly TargetMotion _motion = new();
    private FramingRule _rule;
    private CameraSetup _setup;
    private ControllerOptions _options;

    private double _panRate;
    private double _tiltRate;
    private double _zoomRate;
    private TimeSpan? _lastTimestamp;

    // Lead room must ignore pose jitter, which can look like a fast direction reversal
    // for a single tick. The direction engages only after three consecutive ticks agree.
    private int _leadDirection;
    private int _leadCandidate;
    private int _leadCandidateTicks;
    private const int LeadEngageTicks = 3;

    public FramingController(
        FramingRule rule,
        CameraSetup setup,
        CameraPose initialPose,
        ControllerOptions? options = null)
    {
        _rule = rule;
        _setup = setup;
        _options = options ?? new ControllerOptions();
        Pose = initialPose with { ZoomPosition = Math.Clamp(initialPose.ZoomPosition, 0, MaxZoomPosition) };
    }

    public FramingRule Rule => _rule;
    public ControllerOptions Options => _options;
    public CameraSetup Setup => _setup;
    public CameraPose Pose { get; private set; }

    private double MaxZoomPosition => _setup.Lens.MaxPosition ?? 0;

    /// <summary>
    /// The horizon this tick extrapolates by: the Preview budget plus the camera's measured
    /// command-to-motion when the calibration file has one, or ADR 0005's conservative 250 ms
    /// estimated total when it does not.
    /// </summary>
    public TimeSpan PredictionHorizon =>
        _options.ResolvePredictionHorizon(_setup.CommandToMotion).Horizon;

    /// <summary>Where <see cref="PredictionHorizon"/> came from. Printed, not hidden.</summary>
    public string PredictionHorizonBasis =>
        _options.ResolvePredictionHorizon(_setup.CommandToMotion).Basis;

    public PreviewGeometry Geometry =>
        PreviewGeometry.Create(_setup.Lens.HfovAt(Pose.ZoomPosition), _options.PreviewWidth, _options.PreviewHeight);

    /// <summary>
    /// The tuning surface: retune the Framing rule (and optionally the latency) without losing the
    /// current camera pose or the velocity history, so a change behaves like an operator turning a
    /// knob, not like restarting Follow.
    /// </summary>
    public void Retune(FramingRule rule, ControllerOptions? options = null)
    {
        _rule = rule;
        if (options is not null) _options = options;
    }

    /// <summary>Re-establish the shot and forget motion history: the overlay's Reset.</summary>
    public void ResetPose(CameraPose pose)
    {
        Pose = pose with { ZoomPosition = Math.Clamp(pose.ZoomPosition, 0, MaxZoomPosition) };
        _motion.Reset();
        _panRate = 0;
        _tiltRate = 0;
        _zoomRate = 0;
        _leadDirection = 0;
        _leadCandidate = 0;
        _leadCandidateTicks = 0;
        _lastTimestamp = null;
    }

    public FramingCommand Step(TargetObservation? observation, TimeSpan timestamp)
    {
        var dt = AdvanceClock(timestamp);
        var geometry = Geometry;

        if (observation is null)
            return Hold(geometry);

        _motion.Observe(observation.CentreX, observation.EyeLineY, timestamp, _options.VelocityWindow);

        var vx = _motion.VelocityXPixelsPerSecond;
        var vy = _motion.VelocityYPixelsPerSecond;
        var horizon = PredictionHorizon.TotalSeconds;
        var predictedX = observation.CentreX + vx * horizon;
        var predictedY = observation.EyeLineY + vy * horizon;

        // Lead room: when the speaker is walking, place them behind centre so the space
        // they are heading into is in shot. The direction must be the speaker's direction
        // in the room, not in the frame: once the camera is panning past them the frame
        // velocity reverses even though they have not. Room velocity is the frame velocity
        // plus the camera's own pan rate (pan positive right, frame x positive right). The
        // pixels-to-degrees gain is taken at the speaker's own column, because the atan
        // mapping's slope shrinks toward the frame edge.
        var frameVelocityDegrees = vx * geometry.DegreesPerPixelAt(observation.CentreX);
        var speakerVelocityDegrees = frameVelocityDegrees + _panRate;
        var leadDirection = UpdateLeadDirection(speakerVelocityDegrees);
        var leadPx = leadDirection * _rule.LeadRoomFraction * geometry.Width;

        var desiredX = geometry.Width / 2.0 - leadPx;
        var desiredEyeY = _rule.EyeLineFraction * geometry.Height;

        // Dead zone: only the part of the error outside the box is corrected. That makes
        // the approach decelerate into the box instead of stopping dead at its edge, and a
        // standing speaker inside the box produces no command at all.
        var deadHalfWidth = _rule.DeadZoneWidthFraction * geometry.Width / 2;
        var deadHalfHeight = _rule.DeadZoneHeightFraction * geometry.Height / 2;

        // Convert the error through the atan mapping at the framing point, not by a global
        // degrees-per-pixel factor: away from centre the same pixel spans a smaller angle.
        var excessXPixels = Excess(predictedX - desiredX, deadHalfWidth);
        var excessX = geometry.DegreesFromCentre(desiredX + excessXPixels) -
                      geometry.DegreesFromCentre(desiredX);

        // Positive here means the person sits below the framing eye line, which needs a
        // downward tilt (tilt positive is up).
        var excessYPixels = Excess(predictedY - desiredEyeY, deadHalfHeight);
        var excessY = geometry.DegreesFromCentreY(desiredEyeY) -
                      geometry.DegreesFromCentreY(desiredEyeY + excessYPixels);

        var inDeadZone = excessX == 0 && excessY == 0;

        // Pan positive is right; a person right of where they belong needs a right pan.
        // Tilt positive is up; a person low in frame needs a downward tilt.
        var panDemand = Pose.PanDegrees + excessX;
        var tiltDemand = Pose.TiltDegrees - excessY;

        var zoomTarget = NextZoomTarget(observation.Height, geometry);

        var maxPanRate = _setup.MaxPanRateDegPerSecond(Pose.ZoomPosition);
        var maxTiltRate = _setup.MaxTiltRateDegPerSecond(Pose.ZoomPosition);

        // Rate intent comes from the unrestricted demand, so the camera still reaches the
        // end stop; the integrator clamps there, and anti-windup stops it pushing.
        var panRateDemand = PanBlocked(panDemand) ? 0 : _rule.EasingRatePerSecond * (panDemand - Pose.PanDegrees);
        var tiltRateDemand = TiltBlocked(tiltDemand) ? 0 : _rule.EasingRatePerSecond * (tiltDemand - Pose.TiltDegrees);

        _panRate = RateTowards(_panRate, panRateDemand, maxPanRate, dt);
        _tiltRate = RateTowards(_tiltRate, tiltRateDemand, maxTiltRate, dt);

        // Zoom is a lens position, not an angle, so the degree acceleration limit does not
        // apply; the proportional term already eases it in.
        var zoomRateDemand = _rule.EasingRatePerSecond * (zoomTarget - Pose.ZoomPosition);
        var maxZoomRate = MaxZoomPosition / 2.0;
        _zoomRate = Math.Clamp(zoomRateDemand, -maxZoomRate, maxZoomRate);
        var pan = Pose.PanDegrees + _panRate * dt;
        var tilt = Pose.TiltDegrees + _tiltRate * dt;
        var zoom = Pose.ZoomPosition + _zoomRate * dt;

        var panClamped = ClampPan(pan);
        if (panClamped != pan) _panRate = 0;
        var tiltClamped = ClampTilt(tilt);
        if (tiltClamped != tilt) _tiltRate = 0;
        var zoomClamped = Math.Clamp(zoom, 0, MaxZoomPosition);
        if (zoomClamped != zoom) _zoomRate = 0;

        Pose = new CameraPose(panClamped, tiltClamped, zoomClamped);

        // A stop is a real command: if the controller wants no motion this tick, the camera must be
        // told to stop, or it keeps doing whatever the last velocity command said. Zoom is absolute,
        // so it carries the eased lens position and needs no stop of its own.
        var stopThreshold = _options.StopThresholdDegreesPerSecond;
        var panStopped = _panRate == 0 || Math.Abs(_panRate) < stopThreshold || maxPanRate <= 0;
        var tiltStopped = _tiltRate == 0 || Math.Abs(_tiltRate) < stopThreshold || maxTiltRate <= 0;

        return new FramingCommand(
            PanDegrees: Pose.PanDegrees,
            TiltDegrees: Pose.TiltDegrees,
            ZoomPosition: Pose.ZoomPosition,
            PanRateDegreesPerSecond: _panRate,
            TiltRateDegreesPerSecond: _tiltRate,
            ZoomPositionsPerSecond: _zoomRate,
            InDeadZone: inDeadZone,
            Lost: false,
            ObservedCentreX: observation.CentreX,
            ObservedEyeLineY: observation.EyeLineY,
            PredictedCentreX: predictedX,
            PredictedEyeLineY: predictedY,
            DesiredCentreX: desiredX,
            DesiredEyeLineY: desiredEyeY,
            PanTiltStop: panStopped && tiltStopped);
    }

    private FramingCommand Hold(PreviewGeometry geometry)
    {
        _panRate = 0;
        _tiltRate = 0;
        _zoomRate = 0;
        _leadDirection = 0;
        _leadCandidate = 0;
        _leadCandidateTicks = 0;

        // Lost forgets the velocity estimate so re-acquisition cannot cause a jump.
        _motion.Reset();

        return new FramingCommand(
            PanDegrees: Pose.PanDegrees,
            TiltDegrees: Pose.TiltDegrees,
            ZoomPosition: Pose.ZoomPosition,
            PanRateDegreesPerSecond: 0,
            TiltRateDegreesPerSecond: 0,
            ZoomPositionsPerSecond: 0,
            InDeadZone: false,
            Lost: true,
            ObservedCentreX: double.NaN,
            ObservedEyeLineY: double.NaN,
            PredictedCentreX: double.NaN,
            PredictedEyeLineY: double.NaN,
            DesiredCentreX: geometry.Width / 2.0,
            DesiredEyeLineY: _rule.EyeLineFraction * geometry.Height,
            PanTiltStop: true);
    }

    private double AdvanceClock(TimeSpan timestamp)
    {
        if (_lastTimestamp is null)
        {
            _lastTimestamp = timestamp;
            return 0;
        }

        var dt = timestamp - _lastTimestamp.Value;
        _lastTimestamp = timestamp;

        // A stalled Preview must not become a giant step when it recovers.
        return Math.Clamp(dt.TotalSeconds, 0, 0.5);
    }

    private double NextZoomTarget(double observedHeightPixels, PreviewGeometry geometry)
    {
        var desiredHeightPixels = _rule.ShotScale * geometry.Height;
        if (observedHeightPixels <= 1 || desiredHeightPixels <= 1)
            return Pose.ZoomPosition;

        // Angular height is fixed by the person; the HFOV that renders it at the wanted
        // pixel height scales inversely with the box size.
        var hfovTarget = geometry.HorizontalFieldOfViewDegrees * observedHeightPixels / desiredHeightPixels;
        return _setup.Lens.PositionForHfov(hfovTarget);
    }

    private int UpdateLeadDirection(double speakerVelocityDegreesPerSecond)
    {
        if (_rule.LeadRoomFraction == 0) return 0;

        var wanted = Math.Abs(speakerVelocityDegreesPerSecond) >= _options.LeadRoomMinimumSpeedDegreesPerSecond
            ? Math.Sign(speakerVelocityDegreesPerSecond)
            : 0;

        if (wanted == 0)
        {
            _leadDirection = 0;
            _leadCandidate = 0;
            _leadCandidateTicks = 0;
            return 0;
        }

        if (wanted == _leadDirection)
        {
            _leadCandidate = 0;
            _leadCandidateTicks = 0;
            return _leadDirection;
        }

        if (wanted != _leadCandidate)
        {
            _leadCandidate = wanted;
            _leadCandidateTicks = 1;
            return _leadDirection;
        }

        _leadCandidateTicks++;
        if (_leadCandidateTicks < LeadEngageTicks) return _leadDirection;

        _leadDirection = wanted;
        _leadCandidate = 0;
        _leadCandidateTicks = 0;
        return _leadDirection;
    }

    private static double Excess(double error, double halfDeadZone) =>
        Math.Sign(error) * Math.Max(0, Math.Abs(error) - halfDeadZone);

    private double RateTowards(double current, double wanted, double maxRate, double dt)
    {
        maxRate = Math.Abs(maxRate);
        if (maxRate <= 0) return 0;

        var limited = Math.Clamp(wanted, -maxRate, maxRate);
        var maxChange = _options.AccelerationDegreesPerSecondSquared * dt;
        var next = current + Math.Clamp(limited - current, -maxChange, maxChange);
        return Math.Clamp(next, -maxRate, maxRate);
    }

    private double ClampPan(double degrees) => Math.Clamp(degrees, _setup.PanMinDegrees, _setup.PanMaxDegrees);

    private double ClampTilt(double degrees) => Math.Clamp(degrees, _setup.TiltMinDegrees, _setup.TiltMaxDegrees);

    private bool PanBlocked(double demand) =>
        (demand > _setup.PanMaxDegrees && Pose.PanDegrees >= _setup.PanMaxDegrees) ||
        (demand < _setup.PanMinDegrees && Pose.PanDegrees <= _setup.PanMinDegrees);

    private bool TiltBlocked(double demand) =>
        (demand > _setup.TiltMaxDegrees && Pose.TiltDegrees >= _setup.TiltMaxDegrees) ||
        (demand < _setup.TiltMinDegrees && Pose.TiltDegrees <= _setup.TiltMinDegrees);
}
