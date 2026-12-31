using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: the structured Follow log and the per-Camera screen snapshot. The Pilot's judgement rests
/// on these events: the framing rule and horizon basis in use at start, the estimated geometry and
/// its sources, Lost/re-acquired, steering refusals, and the stop with its cause.
/// </summary>
public class FollowRuntimeLoggingTests
{
    [Fact]
    public async Task Estimated_geometry_rule_and_horizon_basis_are_in_the_snapshot_and_logged_at_start()
    {
        var cam3 = FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam3, estimated: true);
        var calibration = new CalibrationSet(
            [
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam1),
                cam3,
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam4),
            ],
            CalibrationSource.File,
            "estimated.json");
        await using var fixture = new FollowRuntimeFixture(calibration: calibration);

        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, state.State);
        Assert.True(state.Estimated);
        Assert.Equal(3, state.EstimatedFields.Count);
        Assert.Contains(state.EstimatedFields, field =>
            field.Field == "zoom.hfovEstimateDegrees" &&
            field.Source.Contains("ADR 0005", StringComparison.Ordinal));
        var delay = Assert.Single(state.EstimatedFields, field => field.Field == "latencyMs.commandToMotion");
        Assert.Contains("ADR 0005", delay.Source);
        Assert.Contains("estimate", delay.Source, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ShotSize.Waist, state.ShotSize);
        Assert.Equal(FramingRule.Default, state.Rule);
        Assert.Equal(FramingRule.DefaultSource, state.RuleSource);
        Assert.Equal(250, state.PredictionHorizon!.Value.TotalMilliseconds);
        Assert.Contains("ADR 0005", state.HorizonBasis);
        Assert.Contains("estimate", state.HorizonBasis);
        Assert.Null(state.StopCause);
        Assert.Null(state.Reason);

        var started = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.started");
        Assert.Equal(FollowRuntimeFixture.Cam3, started.Fields!["camera"]);
        Assert.Equal("Following", started.Fields["state"]);
        Assert.Equal("Started", started.Fields["outcome"]);
        Assert.NotEqual(string.Empty, started.Fields["reason"]);
        Assert.Equal(true, started.Fields["estimated"]);
        Assert.Equal(state.HorizonBasis, started.Fields["horizon-basis"]);
        Assert.Equal(250d, started.Fields["horizon-ms"]);
        Assert.Contains("zoom.hfovEstimateDegrees", (string)started.Fields["estimated-fields"]!);
        Assert.Contains("latencyMs.commandToMotion", (string)started.Fields["estimated-fields"]!);

        var geometry = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.geometry.estimated");
        Assert.Equal(FollowRuntimeFixture.Cam3, geometry.Fields!["camera"]);
        Assert.Equal("Following", geometry.Fields["state"]);
        Assert.Equal(true, geometry.Fields["estimated"]);
        Assert.Equal("Estimated", geometry.Fields["outcome"]);
        Assert.Contains("estimate", (string)geometry.Fields["reason"]!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("zoom.hfovEstimateDegrees", (string)geometry.Fields["estimated-fields"]!);
        Assert.Contains("latencyMs.commandToMotion", (string)geometry.Fields["estimated-fields"]!);
        Assert.Contains("ADR 0005", (string)geometry.Fields["estimated-fields"]!);

        var rule = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.rule.in-use");
        Assert.Equal(FollowRuntimeFixture.Cam3, rule.Fields!["camera"]);
        Assert.Equal("Following", rule.Fields["state"]);
        Assert.Equal("InUse", rule.Fields["outcome"]);
        Assert.Equal(FramingRule.Default.EyeLineFraction, rule.Fields["eye-line"]);
        Assert.Equal(FramingRule.Default.ShotScale, rule.Fields["shot-scale"]);
        Assert.Equal(FramingRule.Default.LeadRoomFraction, rule.Fields["lead-room"]);
        Assert.Equal(FramingRule.Default.DeadZoneWidthFraction, rule.Fields["dead-zone-width"]);
        Assert.Equal(FramingRule.Default.DeadZoneHeightFraction, rule.Fields["dead-zone-height"]);
        Assert.Equal(FramingRule.Default.EasingRatePerSecond, rule.Fields["easing-per-second"]);
        Assert.Equal(ControllerOptions.DefaultAccelerationDegreesPerSecondSquared, rule.Fields["acceleration-deg-per-second-squared"]);
        Assert.Equal(ControllerOptions.DefaultStopThresholdDegreesPerSecond, rule.Fields["stop-threshold-deg-per-second"]);
        Assert.Equal(FramingRule.DefaultSource, rule.Fields["rule-source"]);
        Assert.Equal(state.HorizonBasis, rule.Fields["horizon-basis"]);
        Assert.Equal(250d, rule.Fields["horizon-ms"]);
    }

    [Fact]
    public async Task A_conservative_delay_marks_measured_curve_and_speed_estimated_in_state_and_logs()
    {
        // The curve and speed are measured, but command-to-motion is null, so Follow uses ADR
        // 0005's conservative 250 ms horizon and must still say **estimated**.
        var calibration = new CalibrationSet(
            [
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam1),
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam3),
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam4),
            ],
            CalibrationSource.File,
            "measured-geometry-estimated-delay.json");
        await using var fixture = new FollowRuntimeFixture(calibration: calibration);

        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.True(state.Estimated);
        var delay = Assert.Single(state.EstimatedFields);
        Assert.Equal("latencyMs.commandToMotion", delay.Field);
        Assert.Contains("ADR 0005", delay.Source);
        Assert.Contains("command-to-motion not measured", delay.Source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(state.EstimatedFields, field => field.Field.StartsWith("zoom.hfov", StringComparison.Ordinal));
        Assert.DoesNotContain(state.EstimatedFields, field => field.Field.StartsWith("speedEstimate", StringComparison.Ordinal));
        Assert.Equal(250, state.PredictionHorizon!.Value.TotalMilliseconds);
        Assert.Contains("estimate", state.HorizonBasis, StringComparison.OrdinalIgnoreCase);

        var started = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.started");
        Assert.Equal(true, started.Fields!["estimated"]);
        Assert.Contains("latencyMs.commandToMotion", (string)started.Fields["estimated-fields"]!);
        Assert.Equal(state.HorizonBasis, started.Fields["horizon-basis"]);
        Assert.Equal(250d, started.Fields["horizon-ms"]);
        var geometry = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.geometry.estimated");
        Assert.Equal(true, geometry.Fields!["estimated"]);
        Assert.Contains("latencyMs.commandToMotion", (string)geometry.Fields["estimated-fields"]!);
    }

    [Fact]
    public async Task Measured_geometry_is_not_labelled_estimated_and_a_measured_delay_sets_the_horizon()
    {
        var cam3 = FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam3) with
        {
            Latency = new LatencyCalibration(TimeSpan.FromMilliseconds(180), 0)
            {
                PositionPollLowerBoundMs = 140,
            },
        };
        var calibration = new CalibrationSet(
            [
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam1),
                cam3,
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam4),
            ],
            CalibrationSource.File,
            "measured.json");
        await using var fixture = new FollowRuntimeFixture(calibration: calibration);

        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.False(state.Estimated);
        Assert.Empty(state.EstimatedFields);
        Assert.DoesNotContain(state.EstimatedFields, field => field.Field == "latencyMs.commandToMotion");
        Assert.Equal(280, state.PredictionHorizon!.Value.TotalMilliseconds);
        Assert.Contains("180 ms measured", state.HorizonBasis);
        Assert.DoesNotContain("140", state.HorizonBasis);
        Assert.DoesNotContain(fixture.Log.Entries, item => item.EventName == "follow.geometry.estimated");
        var started = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.started");
        Assert.Equal(false, started.Fields!["estimated"]);
        Assert.Equal(string.Empty, started.Fields["estimated-fields"]);
        Assert.Equal(state.HorizonBasis, started.Fields["horizon-basis"]);
        Assert.Equal(280d, started.Fields["horizon-ms"]);
    }
}
