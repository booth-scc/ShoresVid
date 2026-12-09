using System.Globalization;

namespace ShoresVid.FramingController;

public enum PanDirection { Stop, Left, Right }

public enum TiltDirection { Stop, Up, Down }

/// <summary>
/// The VISCA pan/tilt velocity command (<c>81 01 06 01 VV WW 0p 0q FF</c>) the controller
/// would send this tick. The prototype prints <see cref="ToHex"/> in its trace panel; it
/// does not open a socket to a camera.
/// </summary>
public sealed record ViscaVelocityCommand(
    int PanSpeed,
    PanDirection PanDirection,
    int TiltSpeed,
    TiltDirection TiltDirection)
{
    public const byte PanLeft = 0x01;
    public const byte PanRight = 0x02;
    public const byte PanStop = 0x03;
    public const byte TiltUp = 0x01;
    public const byte TiltDown = 0x02;
    public const byte TiltStop = 0x03;

    /// <summary>
    /// Speed codes 1..24 pan and 1..20 tilt, scaled linearly from the camera's mechanical
    /// maximum at the current zoom. The code-to-rate mapping is unmeasured, which is exactly
    /// why the prototype sends a position target alongside it and the calibration ticket
    /// measures the curve.
    /// </summary>
    public static ViscaVelocityCommand Create(
        double panRateDegPerSecond,
        double tiltRateDegPerSecond,
        double maxPanRateDegPerSecond,
        double maxTiltRateDegPerSecond,
        double stopThresholdDegPerSecond = 0.02)
    {
        var pan = Math.Abs(panRateDegPerSecond);
        var tilt = Math.Abs(tiltRateDegPerSecond);

        var panSpeed = pan < stopThresholdDegPerSecond || maxPanRateDegPerSecond <= 0
            ? 0
            : Math.Clamp((int)Math.Round(pan / maxPanRateDegPerSecond * 24), 1, 24);
        var tiltSpeed = tilt < stopThresholdDegPerSecond || maxTiltRateDegPerSecond <= 0
            ? 0
            : Math.Clamp((int)Math.Round(tilt / maxTiltRateDegPerSecond * 20), 1, 20);

        return new ViscaVelocityCommand(
            panSpeed,
            panSpeed == 0 ? PanDirection.Stop : panRateDegPerSecond > 0 ? PanDirection.Right : PanDirection.Left,
            tiltSpeed,
            tiltSpeed == 0 ? TiltDirection.Stop : tiltRateDegPerSecond > 0 ? TiltDirection.Up : TiltDirection.Down);
    }

    public bool IsStop => PanSpeed == 0 && TiltSpeed == 0;

    public string ToHex()
    {
        var panByte = PanDirection switch
        {
            PanDirection.Left => PanLeft,
            PanDirection.Right => PanRight,
            _ => PanStop,
        };
        var tiltByte = TiltDirection switch
        {
            TiltDirection.Up => TiltUp,
            TiltDirection.Down => TiltDown,
            _ => TiltStop,
        };

        return string.Create(CultureInfo.InvariantCulture,
            $"81 01 06 01 {PanSpeed:X2} {TiltSpeed:X2} {panByte:X2} {tiltByte:X2} FF");
    }
}
