using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

public class FramingRuleTests
{
    [Fact]
    public void The_prototype_waist_framing_rule_defaults_are_exposed_with_values_and_source()
    {
        var rule = FramingRule.Default;

        Assert.Equal(0.34, rule.EyeLineFraction);
        Assert.Equal(0.72, rule.ShotScale);
        Assert.Equal(0.08, rule.LeadRoomFraction);
        Assert.Equal(0.14, rule.DeadZoneWidthFraction);
        Assert.Equal(0.20, rule.DeadZoneHeightFraction);
        Assert.Equal(3.0, rule.EasingRatePerSecond);

        Assert.Equal(0.45, FramingRule.FullShotScale);
        Assert.Equal(0.72, FramingRule.WaistShotScale);
        Assert.Equal(0.95, FramingRule.CloseShotScale);
        Assert.Equal(0.45, FramingRule.ShotScaleFor(ShotSize.Full));
        Assert.Equal(0.72, FramingRule.ShotScaleFor(ShotSize.Waist));
        Assert.Equal(0.95, FramingRule.ShotScaleFor(ShotSize.Close));

        // These are placeholder defaults from the prototype, not measured tuning.
        Assert.Contains("prototype", FramingRule.DefaultSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not measured", FramingRule.DefaultSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tuning", FramingRule.DefaultSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Controller_mechanics_defaults_are_exposed_with_their_source()
    {
        var options = new ControllerOptions();

        Assert.Equal(100, ControllerOptions.PreviewLatencyBudget.TotalMilliseconds);
        Assert.Equal(250, ControllerOptions.ConservativeFallbackHorizon.TotalMilliseconds);
        Assert.Equal(500, options.VelocityWindow.TotalMilliseconds);
        Assert.Equal(12.0, options.AccelerationDegreesPerSecondSquared);
        Assert.Equal(0.6, options.LeadRoomMinimumSpeedDegreesPerSecond);
        Assert.Equal(0.02, options.StopThresholdDegreesPerSecond);
        Assert.Equal(640, options.PreviewWidth);
        Assert.Equal(360, options.PreviewHeight);

        Assert.Contains("prototype", ControllerOptions.DefaultsSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not measured", ControllerOptions.DefaultsSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("estimate", ControllerOptions.PreviewLatencyBudgetSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ADR 0005", ControllerOptions.ConservativeFallbackSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_shot_size_selects_its_declared_scale_without_changing_the_other_rule_values()
    {
        var close = FramingRule.Default.ForShotSize(ShotSize.Close);

        Assert.Equal(0.95, close.ShotScale);
        Assert.Equal(FramingRule.Default.EyeLineFraction, close.EyeLineFraction);
        Assert.Equal(FramingRule.Default.LeadRoomFraction, close.LeadRoomFraction);
        Assert.Equal(FramingRule.Default.DeadZoneWidthFraction, close.DeadZoneWidthFraction);
        Assert.Equal(FramingRule.Default.EasingRatePerSecond, close.EasingRatePerSecond);
    }
}
