using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerPredictionTests
{
    [Fact]
    public void Without_a_measured_command_delay_the_horizon_is_the_labelled_preview_budget()
    {
        // 100 ms is the NDI|HX3 glass-to-glass ceiling from follow-perception.md §4. It is a budget
        // estimate, not a measurement, and it is the only term when the camera delay is unknown.
        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);

        Assert.Equal(100, ControllerOptions.PreviewLatencyBudget.TotalMilliseconds);
        Assert.Equal(100, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("estimate", controller.PredictionHorizonBasis);
        Assert.Contains("not measured", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void A_measured_command_to_motion_is_added_to_the_preview_budget_not_substituted_for_it()
    {
        // The calibration file's commandToMotion measures command → visible motion, which happens
        // after the preview arrives; the two terms add (runbook §7).
        var setup = TestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(180));
        var controller = new FramingController(TestCamera.Rule(), setup, CameraPose.Origin);

        Assert.Equal(280, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("preview budget 100 ms", controller.PredictionHorizonBasis);
        Assert.Contains("180 ms measured command-to-motion", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void The_operator_horizon_overrides_the_composition_and_says_so()
    {
        var setup = TestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(180));
        var controller = new FramingController(
            TestCamera.Rule(), setup, CameraPose.Origin, TestCamera.Options(TimeSpan.FromMilliseconds(40)));

        Assert.Equal(40, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("operator", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void Latency_compensation_extrapolates_by_the_composed_horizon()
    {
        var setup = TestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(50));
        var controller = new FramingController(TestCamera.Rule(), setup, CameraPose.Origin);

        // 100 ms preview budget + 50 ms measured command delay = 150 ms.
        Assert.Equal(150, controller.PredictionHorizon.TotalMilliseconds);

        FramingCommand? command = null;
        for (var i = 0; i < 3; i++)
        {
            var t = i * 0.1;
            command = controller.Step(
                TestCamera.Standing(300 + 180 * t),
                TimeSpan.FromSeconds(t));
        }

        // 180 px/s for two intervals, then 150 ms ahead: 336 + 180 * 0.150.
        Assert.Equal(363, command!.PredictedCentreX, 6);
        Assert.Equal(336, command.ObservedCentreX, 6);
    }

    [Fact]
    public void A_zero_horizon_does_not_extrapolate()
    {
        var controller = new FramingController(
            TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin,
            TestCamera.Options(TimeSpan.Zero));

        FramingCommand? command = null;
        for (var i = 0; i < 3; i++)
        {
            var t = i * 0.1;
            command = controller.Step(TestCamera.Standing(300 + 180 * t), TimeSpan.FromSeconds(t));
        }

        Assert.Equal(336, command!.PredictedCentreX, 6);
    }

    [Fact]
    public void The_eye_line_is_predicted_too()
    {
        var controller = new FramingController(
            TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin,
            TestCamera.Options(TimeSpan.FromMilliseconds(110)));

        FramingCommand? command = null;
        for (var i = 0; i < 3; i++)
        {
            var t = i * 0.1;
            var shift = 30 * t; // eye line rising at 30 px/s
            command = controller.Step(
                new TargetObservation(320, TopY: 110 + shift, BottomY: 210 + shift),
                TimeSpan.FromSeconds(t));
        }

        // Eye line is 10% below the head top: 126 px at the last frame, plus 3.3 px.
        Assert.Equal(129.3, command!.PredictedEyeLineY, 6);
    }
}
