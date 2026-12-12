namespace ShoresVid.Core.Cameras.Visca;

/// <summary>
/// Payload builders for the commands this transport is allowed to send. Counts are raw 16-bit
/// wire positions carried as four bytes with one hexadecimal nibble each: 0x03E8 is sent as
/// <c>00 03 0E 08</c>. Whether a position space is signed or unsigned is unverified
/// (research §1.2, §10.4), so the transport never interprets a count; it carries the raw value.
/// </summary>
internal static class ViscaCommands
{
    public const byte Terminator = 0xFF;
    public const byte PanSpeedMin = 1;
    public const byte PanSpeedMax = 24;
    public const byte TiltSpeedMin = 1;
    public const byte TiltSpeedMax = 21;
    public const ushort ZoomPositionMax = 0x4000;

    /// <summary><c>81 01 06 02 vv ww 0p0p0p0p 0t0t0t0t FF</c> — absolute pan/tilt.</summary>
    public static byte[] PanTiltAbsolute(ushort panCounts, ushort tiltCounts, byte panSpeed, byte tiltSpeed)
    {
        ValidateSpeed(panSpeed, PanSpeedMin, PanSpeedMax, nameof(panSpeed), "Pan");
        ValidateSpeed(tiltSpeed, TiltSpeedMin, TiltSpeedMax, nameof(tiltSpeed), "Tilt");

        var payload = new byte[15];
        payload[0] = 0x81;
        payload[1] = 0x01;
        payload[2] = 0x06;
        payload[3] = 0x02;
        payload[4] = panSpeed;
        payload[5] = tiltSpeed;
        EncodePosition(panCounts).CopyTo(payload, 6);
        EncodePosition(tiltCounts).CopyTo(payload, 10);
        payload[14] = Terminator;
        return payload;
    }

    /// <summary><c>81 01 04 47 0p0q0r0s FF</c> — absolute zoom, 0 to the documented 0x4000.</summary>
    public static byte[] ZoomAbsolute(ushort position)
    {
        if (position > ZoomPositionMax)
        {
            throw new ArgumentOutOfRangeException(
                nameof(position),
                position,
                $"Zoom position is documented as 0-0x{ZoomPositionMax:X4} (research §4.2); a larger value is refused before it reaches the camera.");
        }

        var payload = new byte[9];
        payload[0] = 0x81;
        payload[1] = 0x01;
        payload[2] = 0x04;
        payload[3] = 0x47;
        EncodePosition(position).CopyTo(payload, 4);
        payload[8] = Terminator;
        return payload;
    }

    /// <summary>
    /// <c>81 01 06 01 03 03 03 03 FF</c> — the explicit PTZ Direct stop. Sending nothing is not a
    /// stop: silence leaves the camera doing whatever the last command said.
    /// </summary>
    public static byte[] PanTiltStop() => [0x81, 0x01, 0x06, 0x01, 0x03, 0x03, 0x03, 0x03, Terminator];

    /// <summary><c>81 09 06 12 FF</c> — pan/tilt position inquiry.</summary>
    public static byte[] PanTiltPositionInquiry() => [0x81, 0x09, 0x06, 0x12, Terminator];

    /// <summary><c>81 09 04 47 FF</c> — zoom position inquiry.</summary>
    public static byte[] ZoomPositionInquiry() => [0x81, 0x09, 0x04, 0x47, Terminator];

    /// <summary>Four bytes, each one hexadecimal nibble, most significant first.</summary>
    public static byte[] EncodePosition(ushort counts) =>
    [
        (byte)(counts >> 12),
        (byte)((counts >> 8) & 0x0F),
        (byte)((counts >> 4) & 0x0F),
        (byte)(counts & 0x0F),
    ];

    private static void ValidateSpeed(byte value, byte min, byte max, string parameter, string axis)
    {
        if (value < min || value > max)
        {
            throw new ArgumentOutOfRangeException(
                parameter,
                value,
                $"{axis} speed must be {min}-{max} (research §1.1).");
        }
    }
}
