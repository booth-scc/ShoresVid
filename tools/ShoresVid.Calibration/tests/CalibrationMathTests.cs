using ShoresVid.Calibration.Calibration;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class CalibrationMathTests
{
    [Fact]
    public void Least_squares_recovers_counts_per_degree_from_a_clean_synthetic_sweep()
    {
        // counts = 160 per degree, with a non-zero encoder origin.
        var samples = new[]
        {
            new CountAngleSample(-30, 160 * -30 + 1000),
            new CountAngleSample(-15, 160 * -15 + 1000),
            new CountAngleSample(0, 1000),
            new CountAngleSample(15, 160 * 15 + 1000),
            new CountAngleSample(30, 160 * 30 + 1000),
        };

        var fit = CalibrationMath.FitAxis(samples);

        Assert.NotNull(fit);
        Assert.Equal(160, fit.CountsPerDegree, 6);
        Assert.Equal(1000, fit.InterceptCounts, 6);
        Assert.Equal(0, fit.MaxResidualDegrees, 6);
        Assert.True(fit.IsLinear);
    }

    [Fact]
    public void A_sweep_that_bends_at_the_extremes_is_not_linear()
    {
        // The 30 degree point is 3 degrees high: 480 counts of error at 160 counts/degree.
        var samples = new[]
        {
            new CountAngleSample(-30, -4800),
            new CountAngleSample(-15, -2400),
            new CountAngleSample(0, 0),
            new CountAngleSample(15, 2400),
            new CountAngleSample(30, 4800 + 480),
        };

        var fit = CalibrationMath.FitAxis(samples);

        Assert.NotNull(fit);
        Assert.True(fit.MaxResidualDegrees > 0.5);
        Assert.False(fit.IsLinear);
    }

    [Fact]
    public void Counts_per_degree_from_the_mechanical_range_uses_the_visited_span()
    {
        // A Sony-style signed camera that clamps at +/-0x6A40: 54,400 counts over 340 degrees.
        var countsPerDegree = CalibrationMath.CountsPerDegreeFromRange(
            minCounts: -0x6A40,
            maxCounts: 0x6A40,
            mechanicalSpanDegrees: 340);

        Assert.Equal(160, countsPerDegree, 6);
    }

    [Fact]
    public void Fields_of_view_closes_for_the_published_wide_endpoint()
    {
        // At 5 m, a 5.7735 m wide visible target subtends 60 degrees.
        var hfov = CalibrationMath.HorizontalFieldOfViewDegrees(
            visibleWidthMetres: 2 * 5 * Math.Tan(30 * Math.PI / 180),
            distanceMetres: 5);

        Assert.Equal(60, hfov, 6);
    }

    [Fact]
    public void Angular_speed_is_counts_travelled_over_counts_per_degree_over_time()
    {
        var degreesPerSecond = CalibrationMath.DegreesPerSecond(
            startCounts: 0,
            endCounts: 3200,
            countsPerDegree: 160,
            elapsed: TimeSpan.FromSeconds(2));

        Assert.Equal(10, degreesPerSecond, 6);
    }

    [Fact]
    public void Speed_from_read_backs_uses_the_measured_travel_and_elapsed_time()
    {
        // 4000 counts at 160 counts/degree is 25 degrees, over 2 s: 12.5 deg/s.
        var speed = CalibrationMath.SpeedFromReadBacks(
            startCounts: 1000,
            endCounts: 5000,
            countsPerDegree: 160,
            elapsed: TimeSpan.FromSeconds(2));

        Assert.NotNull(speed);
        Assert.Equal(12.5, speed.DegreesPerSecond, 6);
        Assert.Equal(25, speed.TravelDegrees, 6);
        Assert.Equal(TimeSpan.FromSeconds(2), speed.Elapsed);
    }

    [Fact]
    public void Speed_from_read_backs_refuses_a_latency_dominated_short_move()
    {
        // 30 counts is 0.19 degrees: the command delay, not the servo, would set this number.
        Assert.Null(CalibrationMath.SpeedFromReadBacks(
            startCounts: 0,
            endCounts: 30,
            countsPerDegree: 160,
            elapsed: TimeSpan.FromSeconds(1)));

        // A move of the right length that completed suspiciously fast is also refused.
        Assert.Null(CalibrationMath.SpeedFromReadBacks(
            startCounts: 0,
            endCounts: 4000,
            countsPerDegree: 160,
            elapsed: TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public void Accuracy_reports_mean_and_max_absolute_count_error()
    {
        var errors = new (int Commanded, int ReadBack)[]
        {
            (1000, 1003),
            (2000, 1997),
            (3000, 3000),
            (4000, 3990),
        };

        var accuracy = CalibrationMath.PositionAccuracy(errors);

        Assert.Equal(4.0, accuracy.MeanAbsoluteCounts, 6);
        Assert.Equal(10, accuracy.MaxAbsoluteCounts);
        Assert.Equal(4, accuracy.Samples);
    }

    [Fact]
    public void Fit_refuses_fewer_than_two_distinct_angles()
    {
        Assert.Null(CalibrationMath.FitAxis([]));
        Assert.Null(CalibrationMath.FitAxis([new CountAngleSample(10, 1600)]));
    }
}
