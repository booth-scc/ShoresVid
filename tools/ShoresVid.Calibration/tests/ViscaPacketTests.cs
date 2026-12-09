using ShoresVid.Calibration.Visca;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class ViscaPacketTests
{
    private static string Hex(byte[] bytes) =>
        string.Join(" ", bytes.Select(b => b.ToString("X2")));

    [Fact]
    public void Command_packet_carries_the_8_byte_set_header_and_payload()
    {
        byte[] payload = [0x81, 0x09, 0x06, 0x12, 0xFF];

        var datagram = ViscaPacket.Command(payload, sequence: 1);

        Assert.Equal("01 00 00 05 00 00 00 01 81 09 06 12 FF", Hex(datagram));
    }

    [Fact]
    public void Inquiry_packet_uses_the_inquiry_type_byte()
    {
        byte[] payload = [0x81, 0x09, 0x06, 0x12, 0xFF];

        var datagram = ViscaPacket.Inquiry(payload, sequence: 7);

        Assert.Equal("01 10 00 05 00 00 00 07 81 09 06 12 FF", Hex(datagram));
    }

    [Fact]
    public void Payload_length_is_big_endian_and_excludes_the_header()
    {
        var payload = new byte[15];
        payload[0] = 0x81;

        var datagram = ViscaPacket.Command(payload, sequence: 2);

        Assert.Equal(0x000F, ViscaPacket.PayloadLength(datagram));
        Assert.Equal(23, datagram.Length);
    }

    [Fact]
    public void Sequence_number_is_written_big_endian()
    {
        var datagram = ViscaPacket.Command([0xFF], sequence: 0x01020304);

        Assert.Equal([0x01, 0x02, 0x03, 0x04], datagram[4..8]);
        Assert.Equal(0x01020304u, ViscaPacket.Sequence(datagram));
    }

    [Fact]
    public void Pan_tilt_absolute_matches_the_documented_sequence()
    {
        var payload = ViscaCommands.PanTiltAbsolute(
            panCounts: 0x03E8,
            tiltCounts: 0x0000,
            panSpeed: 10,
            tiltSpeed: 10);

        Assert.Equal("81 01 06 02 0A 0A 00 03 0E 08 00 00 00 00 FF", Hex(payload));
    }

    [Fact]
    public void Pan_tilt_absolute_encodes_a_negative_position_as_twos_complement_nibbles()
    {
        var payload = ViscaCommands.PanTiltAbsolute(-1, -2);

        // 0xFFFF -> 0F 0F 0F 0F, 0xFFFE -> 0F 0F 0F 0E
        Assert.Equal("81 01 06 02 0A 0A 0F 0F 0F 0F 0F 0F 0F 0E FF", Hex(payload));
    }

    [Fact]
    public void Zoom_absolute_matches_the_documented_sequence_and_nibble_encoding()
    {
        var payload = ViscaCommands.ZoomAbsolute(0x4000);

        Assert.Equal("81 01 04 47 04 00 00 00 FF", Hex(payload));
    }

    [Fact]
    public void Position_inquiries_match_the_documented_sequences()
    {
        Assert.Equal("81 09 06 12 FF", Hex(ViscaCommands.PanTiltPositionInquiry()));
        Assert.Equal("81 09 04 47 FF", Hex(ViscaCommands.ZoomPositionInquiry()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void Pan_speed_outside_1_to_24_is_rejected(int speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViscaCommands.PanTiltAbsolute(0, 0, panSpeed: speed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(22)]
    public void Tilt_speed_outside_1_to_21_is_rejected(int speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViscaCommands.PanTiltAbsolute(0, 0, tiltSpeed: speed));
    }

    [Theory]
    [InlineData(-32769)]
    [InlineData(32768)]
    public void Pan_count_outside_the_16_bit_field_is_rejected(int counts)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViscaCommands.PanTiltAbsolute(counts, 0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0x4001)]
    public void Zoom_outside_the_mechanical_range_is_rejected(int position)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.ZoomAbsolute(position));
    }
}
