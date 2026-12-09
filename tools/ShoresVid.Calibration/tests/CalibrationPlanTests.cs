using ShoresVid.Calibration.Calibration;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class CalibrationPlanTests
{
    private static readonly CameraSpec Camera =
        new("cam-1", "BirdDog X4 Ultra", "192.168.10.183", Fixed: false);

    [Fact]
    public void Plan_starts_with_the_two_position_inquiries()
    {
        var plan = CalibrationPlan.Build(Camera);

        var first = Assert.IsType<PlanStep.Inquiry>(plan[0]);
        var second = Assert.IsType<PlanStep.Inquiry>(plan[1]);
        Assert.Equal(PlanInquiry.PanTiltPosition, first.Kind);
        Assert.Equal(PlanInquiry.ZoomPosition, second.Kind);
    }

    [Fact]
    public void Plan_contains_the_nine_point_zoom_sweep()
    {
        var plan = CalibrationPlan.Build(Camera);

        var zoomTargets = plan.OfType<PlanStep.Zoom>().Select(z => z.Position).ToArray();

        Assert.Equal(9, zoomTargets.Length);
        Assert.Equal(0x0000, zoomTargets[0]);
        Assert.Equal(0x4000, zoomTargets[^1]);
        Assert.Equal(0x0800, zoomTargets[1] - zoomTargets[0]);
    }

    [Fact]
    public void Plan_probes_both_zero_and_0x8000_before_sweeping()
    {
        var plan = CalibrationPlan.Build(Camera);

        var panTiltMoves = plan.OfType<PlanStep.Move>().ToArray();
        Assert.Contains(panTiltMoves, m => m.PanRaw == 0x0000 && m.TiltRaw == 0x0000);
        Assert.Contains(panTiltMoves, m => m.PanRaw == 0x8000 && m.TiltRaw == 0x8000);
    }

    [Fact]
    public void Dry_run_renders_the_exact_first_packets_with_echoed_sequence_numbers()
    {
        var output = DryRunWriter.Render(Camera, CalibrationPlan.Build(Camera));

        Assert.Contains("01 10 00 05 00 00 00 01 81 09 06 12 FF", output);
        Assert.Contains("01 10 00 05 00 00 00 02 81 09 04 47 FF", output);
        Assert.Contains("192.168.10.183", output);
        Assert.Contains("no packets were sent", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dry_run_renders_a_pan_tilt_move_with_nibble_encoded_positions()
    {
        var plan = new PlanStep[]
        {
            new PlanStep.Move("probe", PanRaw: 0x8000, TiltRaw: 0x8000, PanSpeed: 10, TiltSpeed: 10),
        };

        var output = DryRunWriter.Render(Camera, plan);

        Assert.Contains("01 00 00 0F 00 00 00 01 81 01 06 02 0A 0A 08 00 00 00 08 00 00 00 FF", output);
    }

    [Fact]
    public void A_fixed_camera_has_no_plan()
    {
        var maki = new CameraSpec("cam-2s", "Maki Ultra", "192.168.10.137", Fixed: true);

        Assert.Empty(CalibrationPlan.Build(maki));
    }
}
