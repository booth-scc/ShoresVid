namespace ShoresVid.Calibration.Calibration;

/// <summary>One position observation and the moment the inquiry returned it.</summary>
public readonly record struct TimedPosition(TimeSpan At, int Counts);

/// <summary>
/// The part of a move during which an axis was observed to change, derived from the timestamps of
/// the position inquiries themselves.
///
/// The X4 answers a position inquiry in roughly 100–400 ms, several times the 50 ms poll delay, so
/// a window computed from the nominal delay would end at the wrong moment and report a speed the
/// camera never travelled. Taking the interval between the observations removes that assumption:
/// whatever the transport's round trip, the answer describes the same wall-clock window the
/// read-backs did.
/// </summary>
public static class SpeedWindow
{
    /// <summary>
    /// Returns the final position and the time between the first and last observed change, or null
    /// while the axis has not moved, is still moving, or has not been quiet for enough reads.
    /// </summary>
    public static (int EndCounts, TimeSpan Duration)? From(
        IReadOnlyList<TimedPosition> observations,
        int startCounts,
        int requiredStableReads)
    {
        if (requiredStableReads < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requiredStableReads), requiredStableReads, "At least one stable read is required.");
        }

        TimeSpan? firstMotionAt = null;
        TimeSpan? lastChangeAt = null;
        var last = startCounts;
        var stableReads = 0;

        foreach (var observation in observations)
        {
            if (firstMotionAt is null)
            {
                if (observation.Counts != startCounts)
                {
                    firstMotionAt = observation.At;
                    lastChangeAt = observation.At;
                    last = observation.Counts;
                }

                continue;
            }

            if (observation.Counts != last)
            {
                lastChangeAt = observation.At;
                last = observation.Counts;
                stableReads = 0;
                continue;
            }

            stableReads++;
            if (stableReads >= requiredStableReads)
            {
                var duration = lastChangeAt!.Value - firstMotionAt.Value;
                return (last, duration < TimeSpan.Zero ? TimeSpan.Zero : duration);
            }
        }

        return null;
    }
}
