namespace ShoresVid.Core.Follow;

/// <summary>
/// The calibration file's position space: how raw 16-bit VISCA counts are read. A signed camera
/// puts mechanical centre at 0 and negative positions are two's-complement 16-bit wire values. An
/// unsigned camera puts mechanical centre at 0x8000 and every wire value is an unsigned count.
/// Unsigned counts are never read as signed, and signed counts are never read as unsigned.
/// </summary>
public static class PositionCounts
{
    public const int UnsignedCentre = 0x8000;
    public const int SignedMin = short.MinValue;
    public const int SignedMax = short.MaxValue;
    public const int UnsignedMin = 0;
    public const int UnsignedMax = 0xFFFF;

    public static bool IsKnown(string? positionSpace) => positionSpace is "signed" or "unsigned";

    /// <summary>Turns a raw wire value into the signed or unsigned count the file declares.</summary>
    public static int FromWire(ushort rawCounts, string? positionSpace) => positionSpace switch
    {
        "signed" => unchecked((short)rawCounts),
        "unsigned" => rawCounts,
        _ => throw new InvalidOperationException(
            "mount.positionSpace must be 'signed' or 'unsigned' to read a raw count."),
    };

    /// <summary>Turns a count in the file's declared space into the raw 16-bit wire value.</summary>
    public static ushort ToWire(int positionCounts, string? positionSpace) => positionSpace switch
    {
        "signed" => unchecked((ushort)(short)Math.Clamp(positionCounts, SignedMin, SignedMax)),
        "unsigned" => (ushort)Math.Clamp(positionCounts, UnsignedMin, UnsignedMax),
        _ => throw new InvalidOperationException(
            "mount.positionSpace must be 'signed' or 'unsigned' to encode a raw count."),
    };
}
