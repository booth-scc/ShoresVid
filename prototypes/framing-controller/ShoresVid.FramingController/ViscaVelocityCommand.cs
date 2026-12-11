using System.Globalization;
using System.Text;

namespace ShoresVid.FramingController;

public enum PanDirection { Stop, Left, Right }

public enum TiltDirection { Stop, Up, Down }

/// <summary>
/// The VISCA pan/tilt velocity command the controller would send this tick
/// (<c>81 01 06 01 VV WW 0p 0q FF</c>). The bytes are the documented BirdDog/Sony shape
/// (<c>docs/research/birddog-x4-visca.md</c> §3), not a capture: no command in this prototype has
/// been sent to a camera.
///
/// A stop is a real command, never the absence of one: <c>81 01 06 01 03 03 03 03 FF</c>, the
/// documented form with the direction bytes at 03 (the research note writes the same thing as
/// "stop (p=q=3)"). Seven-byte shorthand for this command is not a valid Direct packet, so it is
/// not used.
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

    /// <summary>The explicit pan/tilt stop, sent whenever the controller wants no motion.</summary>
    public static readonly byte[] StopBytes = [0x81, 0x01, 0x06, 0x01, 0x03, 0x03, 0x03, 0x03, 0xFF];

    public static ViscaVelocityCommand Stop { get; } =
        new(0, PanDirection.Stop, 0, TiltDirection.Stop);

    /// <summary>
    /// Speed codes 1..24 pan and 1..20 tilt, scaled linearly from the camera's mechanical
    /// maximum at the current zoom. The code-to-rate mapping is unmeasured, which is exactly
    /// why the prototype sends a position target alongside it and the calibration ticket
    /// measures the curve. A rate below <paramref name="stopThresholdDegPerSecond"/> produces the
    /// stop command, not a zero-speed move.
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

    public byte[] ToBytes()
    {
        if (IsStop)
        {
            return StopBytes;
        }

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

        return
        [
            0x81, 0x01, 0x06, 0x01,
            (byte)PanSpeed, (byte)TiltSpeed,
            panByte, tiltByte,
            0xFF,
        ];
    }

    public string ToHex() => Format(ToBytes());

    internal static string Format(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(bytes.Length * 3);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0) builder.Append(' ');
            builder.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}

/// <summary>
/// The VISCA **absolute** zoom command, <c>81 01 04 47 0p0q0r0s FF</c> (research §1.1): four
/// nibbles of a 16-bit position.
///
/// There is deliberately no velocity zoom here. BirdDog documents no velocity zoom command, and the
/// short form some camera families use is not in the research note; the only zoom bytes this
/// prototype sends are the four-nibble absolute position above. Nothing is sent to stop a zoom
/// because an absolute move ends where it was told to.
///
/// The command is clamped to the camera's **calibrated** <c>zoom.maxPosition</c>, not to the 16-bit
/// field: the vendor's mechanical range is 0–0x4000 (research §1.2/§4.2), and a position above it is
/// not a command the camera has.
/// </summary>
public sealed record ViscaZoomCommand(int Position)
{
    public static ViscaZoomCommand FromPosition(double position, double maxPosition) =>
        new(Math.Clamp((int)Math.Round(position), 0, Math.Max(0, (int)Math.Round(maxPosition))));

    public byte[] ToBytes() =>
    [
        0x81, 0x01, 0x04, 0x47,
        Nibble(Position, 12), Nibble(Position, 8), Nibble(Position, 4), Nibble(Position, 0),
        0xFF,
    ];

    public string ToHex() => ViscaVelocityCommand.Format(ToBytes());

    private static byte Nibble(int value, int shift) => (byte)((value >> shift) & 0x0F);
}
