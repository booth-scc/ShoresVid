using System.Buffers.Binary;

namespace ShoresVid.Core.Cameras.Visca;

/// <summary>
/// A parsed VISCA reply. Parsing is driven by datagram length and payload shape, never by the
/// first two payload bytes alone: <c>90 50</c> is both completion on socket 0 and the prefix of
/// every inquiry reply.
///
/// The position reply shapes are <b>spec-derived, not vendor-documented</b>: research §2.2 records
/// the expected four-nibble-per-axis layout as OUTSTANDING until one real reply is captured. An
/// unrecognised shape is <see cref="Malformed"/>, never a best-effort read.
/// </summary>
internal abstract record ViscaReply
{
    public sealed record Ack(int Socket) : ViscaReply;

    public sealed record Completion(int Socket) : ViscaReply;

    public sealed record PanTilt(ushort PanCounts, ushort TiltCounts) : ViscaReply;

    public sealed record Zoom(ushort Position) : ViscaReply;

    public sealed record Error(int Socket, byte Code, string Description) : ViscaReply;

    /// <summary>A well-formed reply carrying a sequence other than the one expected.</summary>
    public sealed record Stale(uint Sequence) : ViscaReply;

    public sealed record Malformed(string Reason) : ViscaReply;
}

internal static class ViscaReplyParser
{
    private const byte ReplyHeader = 0x90;
    private const byte InquiryReply = 0x50;

    public static ViscaReply Parse(ReadOnlySpan<byte> datagram, uint expectedSequence)
    {
        if (datagram.Length < ViscaDatagram.HeaderLength)
        {
            return new ViscaReply.Malformed(
                $"Datagram is {datagram.Length} bytes, shorter than the 8-byte VISCA header.");
        }

        if (datagram[0] != ViscaDatagram.Version)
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
        var actualLength = datagram.Length - ViscaDatagram.HeaderLength;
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

        var payload = datagram[ViscaDatagram.HeaderLength..];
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

        // Pan/tilt inquiry reply: 90 50 + four pan nibbles + four tilt nibbles + FF (11 bytes).
        // OUTSTANDING: research §2.2 records this layout as a hypothesis, not a captured fact.
        if (payload.Length == 11 && payload[0] == ReplyHeader && payload[1] == InquiryReply)
        {
            if (!TryDecodeNibbles(payload[2..10], out var values, out var reason))
            {
                return new ViscaReply.Malformed(reason);
            }

            var pan = (ushort)((values[0] << 12) | (values[1] << 8) | (values[2] << 4) | values[3]);
            var tilt = (ushort)((values[4] << 12) | (values[5] << 8) | (values[6] << 4) | values[7]);
            return new ViscaReply.PanTilt(pan, tilt);
        }

        // Zoom inquiry reply: 90 50 + four nibbles + FF (7 bytes). Same OUTSTANDING caveat.
        if (payload.Length == 7 && payload[0] == ReplyHeader && payload[1] == InquiryReply)
        {
            if (!TryDecodeNibbles(payload[2..6], out var values, out var reason))
            {
                return new ViscaReply.Malformed(reason);
            }

            var position = (ushort)((values[0] << 12) | (values[1] << 8) | (values[2] << 4) | values[3]);
            return new ViscaReply.Zoom(position);
        }

        return new ViscaReply.Malformed(
            $"Unrecognised VISCA reply payload ({ViscaDatagram.Hex(payload)}).");
    }

    public static string DescribeError(byte code) => code switch
    {
        0x02 => "Syntax error (bad format or illegal parameter)",
        0x03 => "Buffer full (both command sockets are in use)",
        0x04 => "Command canceled",
        0x41 => "Not executable in the current state",
        _ => $"Unknown VISCA error 0x{code:X2}",
    };

    private static bool TryDecodeNibbles(ReadOnlySpan<byte> nibbleBytes, out byte[] values, out string reason)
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
