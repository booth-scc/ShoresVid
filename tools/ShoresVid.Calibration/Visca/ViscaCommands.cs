namespace ShoresVid.Calibration.Visca;

/// <summary>
/// Payload builders for the documented BirdDog X4 Ultra command set. Positions are 16-bit
/// values written as four bytes, each carrying one hexadecimal digit: 0x03E8 is sent as
/// <c>00 03 0E 08</c>. Negative pan/tilt positions are two's complement at the 16-bit boundary.
/// </summary>
public static class ViscaCommands
{
    public const byte Terminator = 0xFF;
    public const int PanSpeedMin = 1;
    public const int PanSpeedMax = 24;
    public const int TiltSpeedMin = 1;
    public const int TiltSpeedMax = 21;
    public const int ZoomPositionMin = 0;
    public const int ZoomPositionMax = 0x4000;

    /// <summary>
    /// <c>81 01 06 02 vv ww 0p0p0p0p 0t0t0t0t FF</c> — absolute pan/tilt.
    /// </summary>
    public static byte[] PanTiltAbsolute(
        int panCounts,
        int tiltCounts,
        int panSpeed = 10,
        int tiltSpeed = 10)
    {
        if (panSpeed is < PanSpeedMin or > PanSpeedMax)
        {
            throw new ArgumentOutOfRangeException(nameof(panSpeed), panSpeed,
                $"Pan speed must be {PanSpeedMin}-{PanSpeedMax}.");
        }

        if (tiltSpeed is < TiltSpeedMin or > TiltSpeedMax)
        {
            throw new ArgumentOutOfRangeException(nameof(tiltSpeed), tiltSpeed,
                $"Tilt speed must be {TiltSpeedMin}-{TiltSpeedMax}.");
        }

        if (panCounts is < short.MinValue or > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(panCounts), panCounts,
                "Pan is a signed 16-bit position.");
        }

        if (tiltCounts is < short.MinValue or > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(tiltCounts), tiltCounts,
                "Tilt is a signed 16-bit position.");
        }

        var payload = new byte[15];
        payload[0] = 0x81;
        payload[1] = 0x01;
        payload[2] = 0x06;
        payload[3] = 0x02;
        payload[4] = (byte)panSpeed;
        payload[5] = (byte)tiltSpeed;
        EncodePosition(panCounts).CopyTo(payload, 6);
        EncodePosition(tiltCounts).CopyTo(payload, 10);
        payload[14] = Terminator;
        return payload;
    }

    /// <summary>
    /// <c>81 01 04 47 0p0q0r0s FF</c> — absolute zoom, 0 (wide or tele, unverified) to 0x4000.
    /// </summary>
    public static byte[] ZoomAbsolute(int zoomPosition)
    {
        if (zoomPosition is < ZoomPositionMin or > ZoomPositionMax)
        {
            throw new ArgumentOutOfRangeException(nameof(zoomPosition), zoomPosition,
                $"Zoom position must be {ZoomPositionMin}-0x{ZoomPositionMax:X4}.");
        }

        var payload = new byte[9];
        payload[0] = 0x81;
        payload[1] = 0x01;
        payload[2] = 0x04;
        payload[3] = 0x47;
        EncodePosition(zoomPosition).CopyTo(payload, 4);
        payload[8] = Terminator;
        return payload;
    }

    /// <summary><c>81 09 06 12 FF</c> — pan/tilt position inquiry.</summary>
    public static byte[] PanTiltPositionInquiry() => [0x81, 0x09, 0x06, 0x12, Terminator];

    /// <summary><c>81 09 04 47 FF</c> — zoom position inquiry.</summary>
    public static byte[] ZoomPositionInquiry() => [0x81, 0x09, 0x04, 0x47, Terminator];

    /// <summary>Four bytes, each one hexadecimal nibble, most significant first.</summary>
    public static byte[] EncodePosition(int counts)
    {
        if (counts is < short.MinValue or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(counts), counts,
                "Position does not fit a 16-bit field.");
        }

        var raw = unchecked((ushort)counts);
        return
        [
            (byte)((raw >> 12) & 0x0F),
            (byte)((raw >> 8) & 0x0F),
            (byte)((raw >> 4) & 0x0F),
            (byte)(raw & 0x0F),
        ];
    }
}
