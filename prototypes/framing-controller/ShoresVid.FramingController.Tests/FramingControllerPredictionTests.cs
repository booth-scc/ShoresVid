using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerPredictionTests
{
    [Fact]
    public void The_default_horizon_is_the_labelled_budget_estimate()
    {
        // 110 ms is the photons-to-command estimate from follow-perception.md §4. It is not a
        // camera measurement and must be labelled as an estimate wherever it is shown.
        Assert.Equal(110, ControllerOptions.DefaultPredictionHorizon.TotalMilliseconds);
        Assert.Null(new ControllerOptions().PredictionHorizon);

        var controller = new FramingController(TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin);
        Assert.Equal(110, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("budget estimate", controller.PredictionHorizonBasis);
        Assert.Contains("not a measurement", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void A_measured_command_to_motion_from_the_calibration_file_is_used_instead_of_the_estimate()
    {
        var setup = TestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(180));
        var controller = new FramingController(TestCamera.Rule(), setup, CameraPose.Origin);

        Assert.Equal(180, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("measured", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void The_operator_horizon_overrides_the_measured_figure_and_says_so()
    {
        var setup = TestCamera.Setup(commandToMotion: TimeSpan.FromMilliseconds(180));
        var controller = new FramingController(
            TestCamera.Rule(), setup, CameraPose.Origin, TestCamera.Options(TimeSpan.FromMilliseconds(40)));

        Assert.Equal(40, controller.PredictionHorizon.TotalMilliseconds);
        Assert.Contains("operator", controller.PredictionHorizonBasis);
    }

    [Fact]
    public void Latency_compensation_extrapolates_by_the_configured_delay()
    {
        var controller = new FramingController(
            TestCamera.Rule(), TestCamera.Setup(), CameraPose.Origin,
            TestCamera.Options(TimeSpan.FromMilliseconds(110)));

        FramingCommand? command = null;
        for (var i = 0; i < 3; i++)
        {
            var t = i * 0.1;
            command = controller.Step(
                TestCamera.Standing(300 + 180 * t),
                TimeSpan.FromSeconds(t));
        }

        // 180 px/s for two intervals, then 110 ms ahead: 336 + 180 * 0.110.
        Assert.Equal(355.8, command!.PredictedCentreX, 6);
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
