using ShoresVid.Calibration.Visca;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class ViscaReplyTests
{
    private static byte[] Reply(byte type, uint sequence, params byte[] payload) =>
        ViscaPacket.Frame((ViscaPacketType)type, payload, sequence).ToArray();

    [Fact]
    public void Parses_ack_and_echoes_the_socket()
    {
        var datagram = Reply(0x11, 1, 0x90, 0x41, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.Equal(new ViscaReply.Ack(1), reply);
    }

    [Fact]
    public void Parses_completion_even_though_it_starts_90_50()
    {
        var datagram = Reply(0x11, 2, 0x90, 0x50, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 2);

        Assert.Equal(new ViscaReply.Completion(0), reply);
    }

    [Fact]
    public void Parses_pan_tilt_position_reply_as_four_nibble_axes()
    {
        var datagram = Reply(
            0x11, 3,
            0x90, 0x50,
            0x01, 0x02, 0x03, 0x04,
            0x05, 0x06, 0x07, 0x08,
            0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 3);

        Assert.Equal(new ViscaReply.PanTiltPosition(0x1234, 0x5678), reply);
    }

    [Fact]
    public void Parses_zoom_position_reply_by_payload_length()
    {
        var datagram = Reply(0x11, 4, 0x90, 0x50, 0x04, 0x00, 0x00, 0x00, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 4);

        Assert.Equal(new ViscaReply.ZoomPosition(0x4000), reply);
    }

    [Theory]
    [InlineData(0x02, "Syntax error")]
    [InlineData(0x03, "Buffer full")]
    [InlineData(0x04, "Command canceled")]
    [InlineData(0x41, "Not executable")]
    public void Parses_error_replies_with_a_description(byte code, string description)
    {
        var datagram = Reply(0x11, 5, 0x90, 0x60, code, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 5);

        var error = Assert.IsType<ViscaReply.Error>(reply);
        Assert.Equal(code, error.Code);
        Assert.StartsWith(description, error.Description);
    }

    [Fact]
    public void Unknown_error_code_still_parses_and_says_it_is_unknown()
    {
        var datagram = Reply(0x11, 6, 0x90, 0x61, 0x7F, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 6);

        var error = Assert.IsType<ViscaReply.Error>(reply);
        Assert.Equal(0x7F, error.Code);
        Assert.Contains("0x7F", error.Description);
    }

    [Fact]
    public void A_reply_to_a_different_sequence_is_stale_not_accepted()
    {
        var datagram = Reply(0x11, 99, 0x90, 0x41, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.Equal(new ViscaReply.Stale(99), reply);
    }

    [Fact]
    public void Rejects_a_datagram_that_is_not_a_reply()
    {
        var datagram = ViscaPacket.Command([0x81, 0xFF], sequence: 1);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        var malformed = Assert.IsType<ViscaReply.Malformed>(reply);
        Assert.Contains("reply", malformed.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rejects_a_reply_whose_declared_length_does_not_match_the_datagram()
    {
        var datagram = Reply(0x11, 1, 0x90, 0x41, 0xFF);
        datagram[3] = 0x04;

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.IsType<ViscaReply.Malformed>(reply);
    }

    [Fact]
    public void Rejects_a_truncated_reply()
    {
        var datagram = new byte[] { 0x01, 0x11, 0x00, 0x03 };

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.IsType<ViscaReply.Malformed>(reply);
    }

    [Fact]
    public void Rejects_a_position_reply_without_a_terminator()
    {
        var datagram = Reply(0x11, 1, 0x90, 0x50, 1, 2, 3, 4, 5, 6, 7, 8, 0xFE);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.IsType<ViscaReply.Malformed>(reply);
    }

    [Fact]
    public void Position_reply_decodes_nibble_bytes_above_0x09()
    {
        // 0x03E8 is four bytes 00 03 0E 08: the third nibble is 0x0E, not an ASCII digit.
        var datagram = Reply(
            0x11, 7,
            0x90, 0x50,
            0x00, 0x03, 0x0E, 0x08,
            0x0A, 0x0B, 0x0C, 0x0D,
            0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 7);

        Assert.Equal(new ViscaReply.PanTiltPosition(0x03E8, 0xABCD), reply);
    }

    [Fact]
    public void Rejects_a_five_nibble_Sony_FR7_reply_instead_of_reading_it_as_fact()
    {
        // The FR7 returns five nibbles per axis and a 0x6000 zoom; the X4 command takes four.
        // Sony's layout is not BirdDog's, so a reply shaped that way must fail loudly.
        var datagram = Reply(
            0x11, 1,
            0x90, 0x50,
            0x00, 0x00, 0x00, 0x00, 0x01,
            0x00, 0x00, 0x00, 0x00, 0x02,
            0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        var malformed = Assert.IsType<ViscaReply.Malformed>(reply);
        Assert.Contains("Unrecognised", malformed.Reason);
    }

    [Fact]
    public void Rejects_position_bytes_that_are_not_nibbles()
    {
        var datagram = Reply(0x11, 1, 0x90, 0x50, 0x1A, 2, 3, 4, 5, 6, 7, 8, 0xFF);

        var reply = ViscaReplyParser.Parse(datagram, expectedSequence: 1);

        Assert.IsType<ViscaReply.Malformed>(reply);
    }
}
