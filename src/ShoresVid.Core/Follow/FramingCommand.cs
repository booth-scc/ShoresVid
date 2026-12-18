namespace ShoresVid.Core.Follow;

/// <summary>
/// What the controller decides for one 10 Hz tick: the room-frame pose and angular rates, the
/// absolute zoom position, and whether this tick requires the **explicit pan/tilt stop**.
///
/// <see cref="PanTiltStop"/> is true whenever both pan and tilt rates are below the stop threshold
/// (including every Lost tick): a tick that wants no motion must send the stop form, because
/// silence leaves the camera doing whatever the last velocity command said. Zoom is absolute, so it
/// carries the current lens position and needs no stop of its own.
/// </summary>
public sealed record FramingCommand(
    double PanDegrees,
    double TiltDegrees,
    double ZoomPosition,
    double PanRateDegreesPerSecond,
    double TiltRateDegreesPerSecond,
    double ZoomPositionsPerSecond,
    bool InDeadZone,
    bool Lost,
    double ObservedCentreX,
    double ObservedEyeLineY,
    double PredictedCentreX,
    double PredictedEyeLineY,
    double DesiredCentreX,
    double DesiredEyeLineY,
    bool PanTiltStop);
