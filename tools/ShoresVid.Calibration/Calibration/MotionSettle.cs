namespace ShoresVid.Calibration.Calibration;

/// <summary>One observed pan/tilt/zoom position, in whatever units the observer reports.</summary>
public readonly record struct PtzSample(int Pan, int Tilt, int Zoom);

/// <summary>
/// Confirms that a move has finished by watching the position until it stops changing.
///
/// The X4 Ultra firmware sends an ACK, but not a dependable completion, for an absolute move; a
/// full-speed 340° pan at speed code 10 also takes about 20 s. Reading the position shortly after
/// the command therefore returns the position the head is still leaving. This waits for the
/// observation to go quiet, which is true whether or not a completion ever arrives.
/// </summary>
public static class MotionSettle
{
    /// <param name="read">Returns the current position from the camera's position inquiries.</param>
    /// <param name="pollInterval">Delay between observations.</param>
    /// <param name="requiredStableReads">
    /// Consecutive unchanged observations needed after the first. Two means the position was
    /// unchanged across two intervals.
    /// </param>
    /// <param name="minimumWait">
    /// How long to keep observing before stability can be accepted. A command takes hundreds of
    /// milliseconds to start moving; without this, the still-unchanged position at the start of the
    /// move looks like a finished move.
    /// </param>
    /// <param name="timeout">How long to wait before declaring that the move never settled.</param>
    public static async Task WaitUntilStableAsync(
        Func<CancellationToken, Task<PtzSample>> read,
        TimeSpan pollInterval,
        int requiredStableReads,
        TimeSpan minimumWait,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (requiredStableReads < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requiredStableReads), requiredStableReads, "At least one stable read is required.");
        }

        var started = DateTime.UtcNow;
        var deadline = started + timeout;
        var last = await read(cancellationToken).ConfigureAwait(false);
        var stableReads = 0;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(pollInterval, cancellationToken).ConfigureAwait(false);
            var current = await read(cancellationToken).ConfigureAwait(false);
            var pastMinimum = DateTime.UtcNow - started >= minimumWait;
            stableReads = pastMinimum && current == last ? stableReads + 1 : 0;
            last = current;
            if (stableReads >= requiredStableReads)
            {
                return;
            }
        }

        throw new TimeoutException(
            $"The camera position did not settle within {timeout.TotalSeconds:0.#} s " +
            $"(last observed {last.Pan}/{last.Tilt}/{last.Zoom}).");
    }
}
