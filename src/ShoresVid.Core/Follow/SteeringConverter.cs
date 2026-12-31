namespace ShoresVid.Core.Follow;

/// <summary>
/// One Follow steering tick in the transport's units: signed pan/tilt velocity codes (positive
/// right/up on the wire, negative left/down, zero stop) and the absolute zoom lens position.
/// </summary>
public sealed record SteeringCounts(int PanVelocity, int TiltVelocity, int ZoomCounts);

/// <summary>
/// Pure conversion from the Framing controller's room-frame angular rates and absolute zoom
/// position to the signed velocity codes and zoom counts the Actuation guard's Follow steering
/// accepts. The code-to-rate mapping is the prototype's linear scale from the calibrated maximum
/// at the current zoom (1..24 pan, 1..20 tilt); it is not a measured curve. The mount's tilt
/// inversion is applied here so the wire direction matches the camera frame.
/// </summary>
public static class SteeringConverter
{
    public const int MaxPanVelocity = 24;
    public const int MaxTiltVelocity = 20;

    public static SteeringCounts FromFramingCommand(
        FramingCommand command,
        CameraSetup setup,
        double stopThresholdDegreesPerSecond = ControllerOptions.DefaultStopThresholdDegreesPerSecond)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(setup);

        var maxPanRate = setup.MaxPanRateDegPerSecond(command.ZoomPosition);
        var maxTiltRate = setup.MaxTiltRateDegPerSecond(command.ZoomPosition);
        var cameraTiltRate = setup.ToCameraTiltRate(command.TiltRateDegreesPerSecond);

        var panVelocity = command.PanTiltStop
            ? 0
            : SignedVelocity(
                command.PanRateDegreesPerSecond,
                maxPanRate,
                MaxPanVelocity,
                stopThresholdDegreesPerSecond);
        var tiltVelocity = command.PanTiltStop
            ? 0
            : SignedVelocity(
                cameraTiltRate,
                maxTiltRate,
                MaxTiltVelocity,
                stopThresholdDegreesPerSecond);

        var maxZoom = setup.Lens.MaxPosition ?? 0;
        var zoom = Math.Clamp(
            (int)Math.Round(command.ZoomPosition, MidpointRounding.AwayFromZero),
            0,
            Math.Max(0, (int)Math.Round(maxZoom, MidpointRounding.AwayFromZero)));

        return new SteeringCounts(panVelocity, tiltVelocity, zoom);
    }

    private static int SignedVelocity(double rate, double maxRate, int maxCode, double stopThreshold)
    {
        var magnitude = Math.Abs(rate);
        if (magnitude < stopThreshold || maxRate <= 0)
        {
            return 0;
        }

        var code = Math.Clamp((int)Math.Round(magnitude / maxRate * maxCode), 1, maxCode);
        return rate < 0 ? -code : code;
    }
}
