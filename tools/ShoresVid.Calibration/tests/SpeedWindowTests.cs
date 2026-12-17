using ShoresVid.Calibration.Calibration;
using Xunit;

namespace ShoresVid.Calibration.Tests;

/// <summary>
/// The timed window comes from the observation timestamps, never from the nominal poll delay: the
/// X4 answers an inquiry in 100-400 ms, so the reads are spaced by the round trip plus the delay.
/// These pin the arithmetic that the live speed sweep depends on.
/// </summary>
public class SpeedWindowTests
{
    private static TimedPosition At(double seconds, int counts) =>
        new(TimeSpan.FromSeconds(seconds), counts);

    [Fact]
    public void The_window_ends_at_the_last_observed_change_not_at_the_confirming_read()
    {
        // Reads are 400-500 ms apart, as they are when the inquiry round trip dominates the poll
        // delay. The head moves from 0.85 s to 1.75 s and is confirmed still at 3.10 s.
        TimedPosition[] observations =
        [
            At(0.00, 1000),
            At(0.40, 1000),
            At(0.85, 1100),
            At(1.30, 1200),
            At(1.75, 1300),
            At(2.20, 1300),
            At(2.65, 1300),
            At(3.10, 1300),
        ];

        var window = SpeedWindow.From(observations, startCounts: 1000, requiredStableReads: 3);

        Assert.NotNull(window);
        Assert.Equal(1300, window!.Value.EndCounts);
        Assert.Equal(TimeSpan.FromSeconds(0.9), window.Value.Duration);
    }

    [Fact]
    public void A_still_moving_axis_has_no_window()
    {
        TimedPosition[] observations =
        [
            At(0.4, 1200),
            At(0.9, 1300),
            At(1.4, 1400),
        ];

        Assert.Null(SpeedWindow.From(observations, startCounts: 1000, requiredStableReads: 3));
    }

    [Fact]
    public void An_axis_that_never_moved_has_no_window()
    {
        TimedPosition[] observations =
        [
            At(0.4, 1000),
            At(0.8, 1000),
            At(1.2, 1000),
        ];

        Assert.Null(SpeedWindow.From(observations, startCounts: 1000, requiredStableReads: 2));
    }

    [Fact]
    public void One_step_then_a_stable_tail_is_a_zero_length_window()
    {
        // The caller's >= 300 ms rule must discard this; it is a single read to the new position,
        // so it measures the inquiry spacing, not the head's motion.
        TimedPosition[] observations =
        [
            At(0.4, 1300),
            At(0.8, 1300),
            At(1.2, 1300),
        ];

        var window = SpeedWindow.From(observations, startCounts: 1000, requiredStableReads: 2);

        Assert.NotNull(window);
        Assert.Equal(TimeSpan.Zero, window!.Value.Duration);
    }
}
