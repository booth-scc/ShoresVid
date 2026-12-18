using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>
/// Fixed datagrams taken from docs/research/birddog-x4-visca.md §1.1, §2.2 and §5.1. These are
/// the wire facts the transport must speak, written as literals so a refactor cannot quietly move
/// a byte. The inquiry reply layouts are the research note's OUTSTANDING hypothesis: pinning them
/// here proves the parser matches the hypothesis, not that a BirdDog sends them.
/// </summary>
public class ViscaWireTests
{
    [Fact]
    public void Absolute_pan_tilt_frames_the_documented_header_speeds_and_four_nibble_positions()
    {
        var datagram = ViscaDatagram.Frame(
            ViscaPacketType.Command,
            ViscaCommands.PanTiltAbsolute(panCounts: 0x03E8, tiltCounts: 0x0000, panSpeed: 10, tiltSpeed: 10),
            sequence: 7);

        Assert.Equal(
            Hex("01 00 00 0F 00 00 00 07 81 01 06 02 0A 0A 00 03 0E 08 00 00 00 00 FF"),
            datagram);
    }

    [Fact]
    public void Absolute_pan_tilt_writes_negative_counts_as_twos_complement_nibbles()
    {
        // -0x6A40 (the H2 pan limit) is 0x95C0 on the wire: 09 05 0C 00.
        var datagram = ViscaDatagram.Frame(
            ViscaPacketType.Command,
            ViscaCommands.PanTiltAbsolute(panCounts: unchecked((ushort)-0x6A40), tiltCounts: 0, panSpeed: 24, tiltSpeed: 21),
            sequence: 0x01020304);

        Assert.Equal(
            Hex("01 00 00 0F 01 02 03 04 81 01 06 02 18 15 09 05 0C 00 00 00 00 00 FF"),
            datagram);
    }

    [Fact]
    public void Absolute_zoom_frames_the_four_nibble_position()
    {
        Assert.Equal(
            Hex("01 00 00 09 00 00 00 02 81 01 04 47 00 00 00 00 FF"),
            ViscaDatagram.Frame(ViscaPacketType.Command, ViscaCommands.ZoomAbsolute(0), 2));

        Assert.Equal(
            Hex("01 00 00 09 00 00 00 03 81 01 04 47 04 00 00 00 FF"),
            ViscaDatagram.Frame(ViscaPacketType.Command, ViscaCommands.ZoomAbsolute(0x4000), 3));
    }

    [Fact]
    public void Zoom_above_the_documented_mechanical_maximum_never_reaches_the_wire()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.ZoomAbsolute(0x4001));
    }

    [Fact]
    public void Follow_pan_tilt_velocity_is_the_documented_ptz_direct_form()
    {
        Assert.Equal(
            Hex("01 00 00 09 00 00 00 03 81 01 06 01 06 03 02 01 FF"),
            ViscaDatagram.Frame(
                ViscaPacketType.Command,
                ViscaCommands.PanTiltVelocity(panVelocity: 6, tiltVelocity: 3),
                3));

        Assert.Equal(
            Hex("81 01 06 01 0C 05 01 02 FF"),
            ViscaCommands.PanTiltVelocity(panVelocity: -12, tiltVelocity: -5));

        Assert.Equal(
            Hex("81 01 06 01 03 03 03 03 FF"),
            ViscaCommands.PanTiltVelocity(panVelocity: 0, tiltVelocity: 0));
    }

    [Fact]
    public void Direct_pan_tilt_bounds_are_pan_24_and_tilt_20_and_higher_codes_never_reach_the_wire()
    {
        Assert.Equal(
            Hex("81 01 06 01 18 14 02 01 FF"),
            ViscaCommands.PanTiltDirect(
                panSpeed: ViscaCommands.DirectPanSpeedMax,
                tiltSpeed: ViscaCommands.DirectTiltSpeedMax,
                panDirection: ViscaCommands.PanRight,
                tiltDirection: ViscaCommands.TiltUp));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViscaCommands.PanTiltDirect(25, 20, ViscaCommands.PanRight, ViscaCommands.TiltUp));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViscaCommands.PanTiltDirect(24, 21, ViscaCommands.PanRight, ViscaCommands.TiltUp));

        Assert.Equal(
            Hex("81 01 06 01 18 14 02 02 FF"),
            ViscaCommands.PanTiltVelocity(panVelocity: 500, tiltVelocity: -500));
        Assert.Equal(
            Hex("81 01 06 01 03 03 03 03 FF"),
            ViscaCommands.PanTiltDirect(0, 0, 0x03, 0x03));
    }

    [Fact]
    public void Absolute_pan_tilt_bounds_are_pan_1_to_24_and_tilt_1_to_21()
    {
        Assert.Equal(
            Hex("81 01 06 02 18 15 00 00 00 00 00 00 00 00 FF"),
            ViscaCommands.PanTiltAbsolute(0, 0, panSpeed: 24, tiltSpeed: 21));

        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.PanTiltAbsolute(0, 0, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.PanTiltAbsolute(0, 0, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.PanTiltAbsolute(0, 0, 25, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ViscaCommands.PanTiltAbsolute(0, 0, 1, 22));
    }

    [Fact]
    public void Stop_is_the_explicit_ptz_direct_stop_not_silence()
    {
        Assert.Equal(
            Hex("01 00 00 09 00 00 00 03 81 01 06 01 03 03 03 03 FF"),
            ViscaDatagram.Frame(ViscaPacketType.Command, ViscaCommands.PanTiltStop(), 3));
    }

    [Fact]
    public void Position_inquiries_use_the_inquiry_packet_type()
    {
        Assert.Equal(
            Hex("01 10 00 05 00 00 00 04 81 09 06 12 FF"),
            ViscaDatagram.Frame(ViscaPacketType.Inquiry, ViscaCommands.PanTiltPositionInquiry(), 4));

        Assert.Equal(
            Hex("01 10 00 05 00 00 00 05 81 09 04 47 FF"),
            ViscaDatagram.Frame(ViscaPacketType.Inquiry, ViscaCommands.ZoomPositionInquiry(), 5));
    }

    [Fact]
    public void Ack_and_completion_are_read_with_their_socket()
    {
        Assert.Equal(
            new ViscaReply.Ack(Socket: 1),
            ViscaReplyParser.Parse(Reply("00 03 00 00 00 07 90 41 FF"), expectedSequence: 7));

        Assert.Equal(
            new ViscaReply.Completion(Socket: 1),
            ViscaReplyParser.Parse(Reply("00 03 00 00 00 07 90 51 FF"), expectedSequence: 7));

        Assert.Equal(
            new ViscaReply.Completion(Socket: 0),
            ViscaReplyParser.Parse(Reply("00 03 00 00 00 07 90 50 FF"), expectedSequence: 7));
    }

    [Fact]
    public void Pan_tilt_inquiry_reply_reads_the_four_nibble_hypothesis()
    {
        var reply = ViscaReplyParser.Parse(
            Reply("00 0B 00 00 00 07 90 50 00 03 0E 08 00 01 02 0C FF"),
            expectedSequence: 7);

        Assert.Equal(new ViscaReply.PanTilt(PanCounts: 0x03E8, TiltCounts: 0x012C), reply);
    }

    [Fact]
    public void Zoom_inquiry_reply_reads_the_four_nibble_hypothesis()
    {
        var reply = ViscaReplyParser.Parse(
            Reply("00 07 00 00 00 07 90 50 01 02 03 04 FF"),
            expectedSequence: 7);

        Assert.Equal(new ViscaReply.Zoom(Position: 0x1234), reply);
    }

    [Fact]
    public void A_three_byte_90_50_payload_is_completion_not_an_inquiry_reply()
    {
        // 90 50 is ambiguous on its own; only the datagram length distinguishes the two.
        var reply = ViscaReplyParser.Parse(
            Reply("00 03 00 00 00 07 90 50 FF"),
            expectedSequence: 7);

        Assert.IsType<ViscaReply.Completion>(reply);
    }

    [Fact]
    public void Camera_errors_keep_their_code_and_socket()
    {
        Assert.Equal(
            new ViscaReply.Error(Socket: 0, Code: 0x03, Description: "Buffer full (both command sockets are in use)"),
            ViscaReplyParser.Parse(Reply("00 04 00 00 00 07 90 60 03 FF"), expectedSequence: 7));

        Assert.Equal(
            new ViscaReply.Error(Socket: 0, Code: 0x02, Description: "Syntax error (bad format or illegal parameter)"),
            ViscaReplyParser.Parse(Reply("00 04 00 00 00 07 90 60 02 FF"), expectedSequence: 7));

        Assert.Equal(
            new ViscaReply.Error(Socket: 1, Code: 0x41, Description: "Not executable in the current state"),
            ViscaReplyParser.Parse(Reply("00 04 00 00 00 07 90 61 41 FF"), expectedSequence: 7));
    }

    [Fact]
    public void A_reply_with_the_wrong_sequence_is_stale_not_a_position()
    {
        var reply = ViscaReplyParser.Parse(
            Reply("00 0B 00 00 00 08 90 50 00 03 0E 08 00 01 02 0C FF"),
            expectedSequence: 7);

        Assert.Equal(new ViscaReply.Stale(Sequence: 8), reply);
    }

    [Theory]
    [InlineData("00 04 00 00 00 07 90 50 00 FF")]          // shorter than either inquiry shape
    [InlineData("00 0A 00 00 00 07 90 50 00 03 0E 08 00 01 02 FF")] // pan/tilt reply missing a nibble
    [InlineData("00 06 00 00 00 07 90 50 01 02 03 FF")]    // zoom reply missing a nibble
    [InlineData("00 0B 00 00 00 07 90 50 1A 03 0E 08 00 01 02 0C FF")] // nibble > 0x0F
    [InlineData("00 0B 00 00 00 07 90 50 00 03 0E 08 00 01 02 0C 00")] // no terminator
    public void Short_or_impossible_replies_are_malformed_not_best_effort_zeros(string payload)
    {
        var reply = ViscaReplyParser.Parse(Reply(payload), expectedSequence: 7);

        Assert.IsType<ViscaReply.Malformed>(reply);
    }

    [Fact]
    public void A_truncated_datagram_is_malformed_even_when_the_length_field_lies()
    {
        // Declares an 11-byte payload but carries 9 bytes after the header.
        var truncated = Hex("01 11 00 0B 00 00 00 07 90 50 00 03 0E 08 00 01 02 FF");

        Assert.IsType<ViscaReply.Malformed>(
            ViscaReplyParser.Parse(truncated, expectedSequence: 7));
    }

    [Fact]
    public void A_datagram_shorter_than_the_header_is_malformed()
    {
        Assert.IsType<ViscaReply.Malformed>(
            ViscaReplyParser.Parse(Hex("01 11 00 03"), expectedSequence: 7));
    }

    [Fact]
    public void A_command_is_not_a_reply()
    {
        Assert.IsType<ViscaReply.Malformed>(
            ViscaReplyParser.Parse(Hex("01 00 00 03 00 00 00 07 90 50 FF"), expectedSequence: 7));
    }

    private static byte[] Reply(string payloadAfterHeader) =>
        Hex("01 11 " + payloadAfterHeader);

    private static byte[] Hex(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Convert.ToByte(part, 16))
            .ToArray();
}
