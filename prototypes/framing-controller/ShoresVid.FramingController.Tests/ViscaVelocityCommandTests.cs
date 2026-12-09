using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

// The bytes are the documented VISCA encoding from docs/research/birddog-x4-visca.md §3, not a
// capture: no command here has been sent to a camera. A changed byte should be a changed test.
public class ViscaVelocityCommandTests
{
    [Fact]
    public void Right_and_up_are_encoded_with_the_documented_bytes()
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
    public void Left_and_down_are_encoded_with_the_documented_bytes()
    {
        var command = ViscaVelocityCommand.Create(-12, -5, 24, 20);

        Assert.Equal("81 01 06 01 0C 05 01 02 FF", command.ToHex());
    }

    [Fact]
    public void Sub_threshold_rates_become_the_explicit_stop_command()
    {
        var command = ViscaVelocityCommand.Create(0.01, -0.01, 24, 20);

        Assert.True(command.IsStop);

        // A stop is a command, not the absence of one: 81 01 06 01 03 03 03 03 FF, the documented
        // Direct form with the direction bytes at 03.
        Assert.Equal("81 01 06 01 03 03 03 03 FF", command.ToHex());
        Assert.Equal(new byte[] { 0x81, 0x01, 0x06, 0x01, 0x03, 0x03, 0x03, 0x03, 0xFF }, command.ToBytes());
    }

    [Fact]
    public void A_zero_max_rate_also_stops_rather_than_sending_speed_zero_in_a_direction()
    {
        var command = ViscaVelocityCommand.Create(5, 5, maxPanRateDegPerSecond: 0, maxTiltRateDegPerSecond: 0);

        Assert.True(command.IsStop);
        Assert.Equal("81 01 06 01 03 03 03 03 FF", command.ToHex());
    }

    [Fact]
    public void Zoom_commands_drive_tele_and_wide_and_stop_explicitly()
    {
        var tele = ViscaZoomCommand.Create(zoomPositionsPerSecond: 4000, maxPositionsPerSecond: 8192);
        var wide = ViscaZoomCommand.Create(zoomPositionsPerSecond: -4000, maxPositionsPerSecond: 8192);
        var stop = ViscaZoomCommand.Create(zoomPositionsPerSecond: 0.1, maxPositionsPerSecond: 8192);

        Assert.Equal("81 01 04 07 23 FF", tele.ToHex());
        Assert.Equal("81 01 04 07 33 FF", wide.ToHex());
        Assert.True(stop.IsStop);
        Assert.Equal("81 01 04 07 03 FF", stop.ToHex());
    }
}
