using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Tests;

// The bytes are the documented VISCA encoding from docs/research/birddog-x4-visca.md §1.1 and §3,
// not a capture: no command here has been sent to a camera. A changed byte should be a changed test.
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
    public void Zoom_is_the_documented_absolute_command_with_four_nibbles()
    {
        // Zoom position 0x4000: four nibbles 04 00 00 00, exactly the shape in research §1.1.
        var zoom = ViscaZoomCommand.FromPosition(0x4000, maxPosition: 0x4000);

        Assert.Equal("81 01 04 47 04 00 00 00 FF", zoom.ToHex());
        Assert.Equal(new byte[] { 0x81, 0x01, 0x04, 0x47, 0x04, 0x00, 0x00, 0x00, 0xFF }, zoom.ToBytes());
    }

    [Fact]
    public void Zoom_clamps_to_the_calibrated_mechanical_maximum_not_the_16_bit_field()
    {
        // 0x4000 is the vendor's zoom maximum; asking beyond it must not produce 0xFFFF.
        Assert.Equal(0x4000, ViscaZoomCommand.FromPosition(99999, maxPosition: 0x4000).Position);
        Assert.Equal("81 01 04 47 04 00 00 00 FF", ViscaZoomCommand.FromPosition(99999, 0x4000).ToHex());

        // A camera calibrated to a smaller maximum clamps there.
        Assert.Equal(0x0800, ViscaZoomCommand.FromPosition(4000, maxPosition: 0x0800).Position);

        Assert.Equal(0, ViscaZoomCommand.FromPosition(-50, maxPosition: 0x4000).Position);
        Assert.Equal("81 01 04 47 00 03 0E 08 FF", ViscaZoomCommand.FromPosition(0x03E8, 0x4000).ToHex());
    }

    [Fact]
    public void No_velocity_zoom_command_exists_in_this_prototype()
    {
        // BirdDog documents no velocity zoom, so the only zoom payload this project can emit is the
        // absolute one. Guard against a future "convenience" stop or 2p/3p byte creeping back in.
        var zoomBytes = ViscaZoomCommand.FromPosition(1234, maxPosition: 0x4000).ToBytes();

        Assert.Equal(0x47, zoomBytes[3]);
        Assert.Equal(9, zoomBytes.Length);
        Assert.Equal(0xFF, zoomBytes[^1]);
    }
}
