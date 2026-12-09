using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

public class ViscaVelocityCommandTests
{
    [Fact]
    public void Right_and_up_are_encoded_with_the_measured_bytes()
    {
        var command = ViscaVelocityCommand.Create(
            panRateDegPerSecond: 6,
            tiltRateDegPerSecond: 3,
            maxPanRateDegPerSecond: 24,
            maxTiltRateDegPerSecond: 20);

        Assert.Equal(6, command.PanSpeed);
        Assert.Equal(PanDirection.Right, command.PanDirection);
        Assert.Equal(3, command.TiltSpeed);
        Assert.Equal(TiltDirection.Up, command.TiltDirection);
        Assert.Equal("81 01 06 01 06 03 02 01 FF", command.ToHex());
    }

    [Fact]
    public void Left_and_down_are_encoded_with_the_measured_bytes()
    {
        var command = ViscaVelocityCommand.Create(-12, -5, 24, 20);

        Assert.Equal("81 01 06 01 0C 05 01 02 FF", command.ToHex());
    }

    [Fact]
    public void Sub_threshold_rates_become_a_stop_command()
    {
        var command = ViscaVelocityCommand.Create(0.01, -0.01, 24, 20);

        Assert.True(command.IsStop);
        Assert.Equal("81 01 06 01 00 00 03 03 FF", command.ToHex());
    }
}
