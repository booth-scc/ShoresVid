using System.Buffers.Binary;

namespace ShoresVid.Calibration.Visca;

/// <summary>
/// A parsed VISCA reply. Parsing is driven by datagram length and payload shape, never by the
/// first two payload bytes alone: <c>90 50</c> is both completion on socket 0 and the prefix of
/// every inquiry reply.
///
/// The position-reply shapes are **spec-derived, not vendor-documented**: `docs/research/
/// birddog-x4-visca.md` §2.2 records the expected four-nibble-per-axis layout as OUTSTANDING until
/// one real reply is captured. Nothing here is known to match a BirdDog yet, so an unrecognised
/// shape is a <see cref="ViscaReply.Malformed"/> failure, never a best-effort read.
/// </summary>
public abstract record ViscaReply
{
    public sealed record Ack(int Socket) : ViscaReply;

    public sealed record Completion(int Socket) : ViscaReply;

    public sealed record PanTiltPosition(ushort PanCounts, ushort TiltCounts) : ViscaReply;

    public sealed record ZoomPosition(ushort Position) : ViscaReply;

    public sealed record Error(int Socket, byte Code, string Description) : ViscaReply;

    /// <summary>A well-formed reply carrying a sequence number other than the outstanding one.</summary>
    public sealed record Stale(uint Sequence) : ViscaReply;

    public sealed record Malformed(string Reason) : ViscaReply;
}

public static class ViscaReplyParser
{
    // Device address 1 replies: 0x90 + socket in the low nibble.
    private const byte ReplyHeader = 0x90;
    private const byte ReplyInquiry = 0x50;

    public static ViscaReply Parse(ReadOnlySpan<byte> datagram, uint expectedSequence)
    {
        if (datagram.Length < ViscaPacket.HeaderLength)
        {
            return new ViscaReply.Malformed(
                $"Datagram is {datagram.Length} bytes, shorter than the 8-byte VISCA header.");
        }

        if (datagram[0] != ViscaPacket.Version)
        {
            return new ViscaReply.Malformed(
                $"Unexpected VISCA version byte 0x{datagram[0]:X2} (expected 0x01).");
        }

        if (datagram[1] != (byte)ViscaPacketType.Reply)
        {
            return new ViscaReply.Malformed(
                $"Not a reply: packet type 0x{datagram[1]:X2} (expected 0x11).");
        }

        var declaredLength = BinaryPrimitives.ReadUInt16BigEndian(datagram[2..4]);
        var actualLength = datagram.Length - ViscaPacket.HeaderLength;
        if (declaredLength != actualLength)
        {
            return new ViscaReply.Malformed(
                $"Declared payload length {declaredLength} does not match {actualLength} bytes received.");
        }

        var sequence = BinaryPrimitives.ReadUInt32BigEndian(datagram[4..8]);
        if (sequence != expectedSequence)
        {
            return new ViscaReply.Stale(sequence);
        }

        var payload = datagram[ViscaPacket.HeaderLength..];
        if (payload.IsEmpty)
        {
            return new ViscaReply.Malformed("Reply payload is empty.");
        }

        if (payload[^1] != ViscaCommands.Terminator)
        {
            return new ViscaReply.Malformed("Reply payload has no 0xFF terminator.");
        }

        if (payload.Length == 3 && payload[0] == ReplyHeader)
        {
            var socket = payload[1] & 0x0F;
            return (payload[1] & 0xF0) switch
            {
                0x40 => new ViscaReply.Ack(socket),
                0x50 => new ViscaReply.Completion(socket),
                _ => new ViscaReply.Malformed(
                    $"Unrecognised 3-byte reply header 0x{payload[0]:X2} 0x{payload[1]:X2}."),
            };
        }

        if (payload.Length == 4 && payload[0] == ReplyHeader && (payload[1] & 0xF0) == 0x60)
        {
            var socket = payload[1] & 0x0F;
            var code = payload[2];
            return new ViscaReply.Error(socket, code, DescribeError(code));
        }

        // Pan/tilt inquiry: 90 50 + four pan nibbles + four tilt nibbles + FF (11 bytes).
        // SPEC-DERIVED, NOT CAPTURED: research §2.2 lists this layout as OUTSTANDING. A reply that
        // does not have exactly this shape (for example Sony's five-nibble FR7 reply) falls through
        // to the loud "Unrecognised" failure below rather than being read as if it matched.
        if (payload.Length == 11 && payload[0] == ReplyHeader && payload[1] == ReplyInquiry)
        {
            if (!TryDecodeNibbles(payload[2..10], out var values, out var reason))
            {
                return new ViscaReply.Malformed(reason);
            }

            var pan = (ushort)((values[0] << 12) | (values[1] << 8) | (values[2] << 4) | values[3]);
            var tilt = (ushort)((values[4] << 12) | (values[5] << 8) | (values[6] << 4) | values[7]);
            return new ViscaReply.PanTiltPosition(pan, tilt);
        }

        // Zoom inquiry: 90 50 + four nibbles + FF (7 bytes). Spec-derived; see the pan/tilt note.
        if (payload.Length == 7 && payload[0] == ReplyHeader && payload[1] == ReplyInquiry)
        {
            if (!TryDecodeNibbles(payload[2..6], out var values, out var reason))
            {
                return new ViscaReply.Malformed(reason);
            }

            var position = (ushort)((values[0] << 12) | (values[1] << 8) | (values[2] << 4) | values[3]);
            return new ViscaReply.ZoomPosition(position);
        }

        return new ViscaReply.Malformed(
            $"Unrecognised VISCA reply payload ({ViscaPacket.Hex(payload)}).");
    }

    public static string DescribeError(byte code) => code switch
    {
        0x02 => "Syntax error (bad format or illegal parameter)",
        0x03 => "Buffer full (both command sockets are in use)",
        0x04 => "Command canceled",
        0x41 => "Not executable in the current state",
        _ => $"Unknown VISCA error 0x{code:X2}",
    };

    private static bool TryDecodeNibbles(
        ReadOnlySpan<byte> nibbleBytes,
        out byte[] values,
        out string reason)
    {
        values = new byte[nibbleBytes.Length];
        for (var i = 0; i < nibbleBytes.Length; i++)
        {
            if (nibbleBytes[i] > 0x0F)
            {
                values = [];
                reason = $"Position nibble 0x{nibbleBytes[i]:X2} at offset {i} is larger than 0x0F.";
                return false;
            }

            values[i] = nibbleBytes[i];
        }

        reason = string.Empty;
        return true;
    }
}
