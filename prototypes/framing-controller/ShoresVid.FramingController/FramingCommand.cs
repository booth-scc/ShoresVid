namespace ShoresVid.FramingController;

/// <summary>
/// What the controller decides for one 100 ms tick. Angles and rates are what a drive-mode caller
/// would encode as VISCA; the pixel fields are what the offline overlay draws.
///
/// <see cref="Visca"/> and <see cref="ViscaZoom"/> are always present: a tick that wants no motion
/// carries the explicit stop commands, because "no command" leaves a camera moving.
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
    ViscaVelocityCommand Visca,
    ViscaZoomCommand ViscaZoom);
