using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class FramingControllerPredictionTests
{
    [Fact]
    public void Prediction_horizon_defaults_to_the_measured_110_ms()
    {
        Assert.Equal(110, new ControllerOptions().PredictionHorizon.TotalMilliseconds);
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
