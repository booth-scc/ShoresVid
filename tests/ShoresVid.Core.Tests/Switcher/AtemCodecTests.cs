using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

public class AtemCodecTests
{
    // Every fixture below is written out by hand from the packet layout in
    // docs/research/atem-bmdp.md, not produced by the encoder under test.

    [Fact]
    public void The_handshake_is_a_syn_packet_with_the_documented_eight_byte_payload()
    {
        var bytes = AtemCodec.EncodeHandshake(0x1337);

        Assert.Equal(
            new byte[]
            {
                0x10, 0x14, // flags 0b00010 (SYN), packet length 20 including the header
                0x13, 0x37, // session id
                0x00, 0x00, // acknowledged packet id (not an ACK)
                0x00, 0x00, // retransmit request
                0x00, 0x00, // reserved
                0x00, 0x00, // packet id
                0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // connection status 1 = hello
            },
            bytes);
    }

    [Fact]
    public void An_ack_packet_carries_the_acked_id_and_does_not_advance_the_packet_id()
    {
        var bytes = AtemCodec.EncodeAck(0x8001, ackedPacketId: 7);

        Assert.Equal(
            new byte[]
            {
                0x80, 0x0C, // flags 0b10000 (ACK), packet length 12
                0x80, 0x01, // session id
                0x00, 0x07, // acknowledged packet id
                0x00, 0x00, // retransmit request
                0x00, 0x00, // reserved
                0x00, 0x00, // packet id (ACKs do not advance it)
            },
            bytes);
    }

    [Fact]
    public void The_ack_for_the_empty_end_of_dump_packet_sets_the_reserved_field_to_0x61()
    {
        var bytes = AtemCodec.EncodeAck(0x8001, ackedPacketId: 0x1234, endOfInitialDump: true);

        // The remote sequence field is a big-endian 16-bit value, so 0x61 is 00 61.
        Assert.Equal(0x00, bytes[8]);
        Assert.Equal(0x61, bytes[9]);
        Assert.Equal(0x80, bytes[0]);
        Assert.Equal(0x0C, bytes[1]);
    }

    [Fact]
    public void A_keepalive_is_an_empty_reliable_packet_that_advances_the_packet_id()
    {
        var bytes = AtemCodec.EncodeKeepAlive(0x8001, packetId: 1);

        Assert.Equal(
            new byte[]
            {
                0x08, 0x0C, // flags 0b00001 (reliable/ACK request), packet length 12
                0x80, 0x01, // session id
                0x00, 0x00, // acknowledged packet id
                0x00, 0x00, // retransmit request
                0x00, 0x00, // reserved
                0x00, 0x01, // packet id
            },
            bytes);
    }

    [Fact]
    public void A_handshake_reply_carries_a_status_byte_rather_than_command_blocks()
    {
        var datagram = new byte[]
        {
            0x10, 0x14, // NewSessionId, length 20
            0x80, 0x01, // the session assigned by the switcher
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // status 2 = accepted
        };

        Assert.True(AtemCodec.TryDecodePacket(datagram, out var packet, out var error), error);
        Assert.Empty(packet!.Commands);
        Assert.True(AtemCodec.TryReadHandshakeReply(packet, out var status));
        Assert.Equal(0x02, status);
        Assert.True(AtemCodec.IsAcceptedHandshake(status));
    }

    [Fact]
    public void A_program_input_command_decodes_the_mix_effect_and_source()
    {
        var datagram = new byte[]
        {
            0x08, 0x18, // reliable, length 24 = 12 header + 12 command
            0x80, 0x01, // session
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x05, // packet id 5
            0x00, 0x0C, // command length 12 including its 8-byte header
            0x00, 0x00, // padding
            0x50, 0x72, 0x67, 0x49, // "PrgI"
            0x00, 0x00, 0x00, 0x03, // M/E 0, source 3
        };

        Assert.True(AtemCodec.TryDecodePacket(datagram, out var packet, out var error), error);
        var command = Assert.Single(packet!.Commands);
        Assert.Equal("PrgI", command.Name);
        Assert.True(AtemCodec.TryReadProgramInput(command, out var mixEffect, out var source));
        Assert.Equal(0, mixEffect);
        Assert.Equal(3, source);
    }

    [Fact]
    public void A_preview_input_command_decodes_even_though_it_carries_four_vendor_bytes()
    {
        var command = new AtemCommand(
            "PrvI",
            [0x00, 0x00, 0x00, 0x04, 0x00, 0x0A, 0x13, 0x01]);

        Assert.True(AtemCodec.TryReadPreviewInput(command, out var mixEffect, out var source));
        Assert.Equal(0, mixEffect);
        Assert.Equal(4, source);
    }

    [Fact]
    public void A_transition_position_command_decodes_the_in_transition_flag()
    {
        var command = new AtemCommand(
            "TrPs",
            [0x00, 0x01, 0x28, 0x00, 0x13, 0x88, 0x00, 0x00]);

        Assert.True(AtemCodec.TryReadTransitionPosition(command, out var mixEffect, out var inTransition));
        Assert.Equal(0, mixEffect);
        Assert.True(inTransition);

        Assert.True(AtemCodec.TryReadTransitionPosition(
            new AtemCommand("TrPs", [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]),
            out _,
            out inTransition));
        Assert.False(inTransition);
    }

    [Fact]
    public void A_packet_with_several_commands_round_trips()
    {
        var program = AtemCodec.EncodeCommand("PrgI", [0x00, 0x00, 0x00, 0x03]);
        var preview = AtemCodec.EncodeCommand("PrvI", [0x00, 0x00, 0x00, 0x04]);

        var datagram = AtemCodec.EncodePacket(
            AtemPacketFlags.AckRequest,
            sessionId: 0x8001,
            ackedPacketId: 0,
            packetId: 9,
            [.. program, .. preview]);

        Assert.True(AtemCodec.TryDecodePacket(datagram, out var packet, out var error), error);
        Assert.Equal(AtemPacketFlags.AckRequest, packet!.Header.Flags);
        Assert.Equal(0x8001, packet.Header.SessionId);
        Assert.Equal(9, packet.Header.PacketId);
        Assert.Collection(
            packet.Commands,
            command => Assert.Equal("PrgI", command.Name),
            command => Assert.Equal("PrvI", command.Name));
    }

    [Theory]
    [InlineData(new byte[] { 0x08, 0x0C, 0x80 })]
    [InlineData(new byte[] { 0x08, 0x18, 0x80, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x0C })]
    [InlineData(new byte[] { 0x08, 0x18, 0x80, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x04, 0x00, 0x00, 0x50, 0x72, 0x67, 0x49, 0x00, 0x00, 0x00, 0x03 })]
    [InlineData(new byte[] { 0x08, 0x18, 0x80, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x20, 0x00, 0x00, 0x50, 0x72, 0x67, 0x49, 0x00, 0x00, 0x00, 0x03 })]
    [InlineData(new byte[] { 0x08, 0x18, 0x80, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x0C, 0x00, 0x00, 0x50, 0x72, 0x01, 0x49, 0x00, 0x00, 0x00, 0x03 })]
    public void A_truncated_or_malformed_packet_is_rejected_with_a_reason(byte[] datagram)
    {
        Assert.False(AtemCodec.TryDecodePacket(datagram, out var packet, out var error));
        Assert.Null(packet);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
