using ShoresVid.Calibration.Calibration;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class MotionSettleTests
{
    [Fact]
    public async Task Waits_for_two_consecutive_equal_observations()
    {
        var positions = new Queue<PtzSample>(
        [
            new PtzSample(1, 0, 0),
            new PtzSample(2, 0, 0),
            new PtzSample(3, 0, 0),
            new PtzSample(3, 0, 0),
            new PtzSample(3, 0, 0),
        ]);
        var reads = 0;

        await MotionSettle.WaitUntilStableAsync(
            _ =>
            {
                reads++;
                return Task.FromResult(positions.Dequeue());
            },
            pollInterval: TimeSpan.FromMilliseconds(1),
            requiredStableReads: 2,
            minimumWait: TimeSpan.Zero,
            timeout: TimeSpan.FromSeconds(1),
            CancellationToken.None);

        // One initial read, then 2, 3, 3 (first stable) and 3 (second stable).
        Assert.Equal(5, reads);
    }

    [Fact]
    public async Task Movement_that_never_stops_times_out_instead_of_reading_a_moving_position()
    {
        var position = 0;

        var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
            MotionSettle.WaitUntilStableAsync(
                _ => Task.FromResult(new PtzSample(++position, 0, 0)),
                pollInterval: TimeSpan.FromMilliseconds(1),
                requiredStableReads: 2,
                minimumWait: TimeSpan.Zero,
                timeout: TimeSpan.FromMilliseconds(25),
                CancellationToken.None));

        Assert.Contains("did not settle", exception.Message);
    }

    [Fact]
    public async Task At_least_one_stable_read_is_required()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            MotionSettle.WaitUntilStableAsync(
                _ => Task.FromResult(new PtzSample(0, 0, 0)),
                pollInterval: TimeSpan.FromMilliseconds(1),
                requiredStableReads: 0,
                minimumWait: TimeSpan.Zero,
                timeout: TimeSpan.FromSeconds(1),
                CancellationToken.None));
    }

    [Fact]
    public async Task A_still_unchanged_position_is_not_accepted_before_the_move_can_have_started()
    {
        var reads = 0;

        await MotionSettle.WaitUntilStableAsync(
            _ =>
            {
                reads++;
                return Task.FromResult(new PtzSample(0, 0, 0));
            },
            pollInterval: TimeSpan.FromMilliseconds(5),
            requiredStableReads: 1,
            minimumWait: TimeSpan.FromMilliseconds(60),
            timeout: TimeSpan.FromSeconds(1),
            CancellationToken.None);

        // With no minimum wait this would return after two reads; the command needs time to move.
        Assert.True(reads >= 3, $"Expected at least three reads, got {reads}.");
    }
}

