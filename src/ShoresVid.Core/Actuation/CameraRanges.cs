namespace ShoresVid.Core.Actuation;

/// <summary>
/// One place for the raw position arithmetic both the guard and the camera service need. A count is
/// a 16-bit wire value; a signed nudge is added to the reported position and must stay inside that
/// space. The sign of an axis is unverified, so nothing here interprets a direction.
/// </summary>
internal static class CameraRanges
{
    public const int ZoomPositionMax = 0x4000;

    public static bool InRange(long value) => value is >= 0 and <= ushort.MaxValue;

    public static bool ZoomInRange(long value) => value is >= 0 and <= ZoomPositionMax;

    public static bool TryAdd(ushort position, int delta, out ushort next)
    {
        var candidate = position + (long)delta;
        if (!InRange(candidate))
        {
            next = 0;
            return false;
        }

        next = (ushort)candidate;
        return true;
    }
}
