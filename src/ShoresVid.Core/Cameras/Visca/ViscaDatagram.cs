using System.Buffers.Binary;

namespace ShoresVid.Core.Cameras.Visca;

/// <summary>The three VISCA-over-IP packet types the transport uses.</summary>
internal enum ViscaPacketType : byte
{
    Command = 0x00,
    Inquiry = 0x10,
    Reply = 0x11,
}

/// <summary>
/// The 8-byte VISCA-over-IP header: version <c>01</c>, packet type, big-endian payload length
/// (excluding the header) and the 32-bit sequence number the camera echoes in every reply.
/// </summary>
internal static class ViscaDatagram
{
    public const int HeaderLength = 8;
    public const byte Version = 0x01;

    public static byte[] Frame(ViscaPacketType type, ReadOnlySpan<byte> payload, uint sequence)
    {
        if (payload.Length > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(payload),
                "A VISCA-over-IP payload does not fit a 16-bit length.");
        }

        var datagram = new byte[HeaderLength + payload.Length];
        datagram[0] = Version;
        datagram[1] = (byte)type;
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2, 2), (ushort)payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(datagram.AsSpan(4, 4), sequence);
        payload.CopyTo(datagram.AsSpan(HeaderLength));
        return datagram;
    }

    /// <summary>
    /// Reads the header without trusting the payload. Returns false for anything shorter than a
    /// header or carrying a version other than 0x01; the caller logs and drops it.
    /// </summary>
    public static bool TryReadHeader(
        ReadOnlySpan<byte> datagram,
        out ViscaPacketType type,
        out ushort payloadLength,
        out uint sequence)
    {
        type = default;
        payloadLength = 0;
        sequence = 0;

        if (datagram.Length < HeaderLength || datagram[0] != Version)
        {
            return false;
        }

        type = (ViscaPacketType)datagram[1];
        payloadLength = BinaryPrimitives.ReadUInt16BigEndian(datagram[2..4]);
        sequence = BinaryPrimitives.ReadUInt32BigEndian(datagram[4..8]);
        return true;
    }

    public static string Hex(ReadOnlySpan<byte> bytes) =>
        bytes.IsEmpty ? string.Empty : string.Join(" ", bytes.ToArray().Select(b => b.ToString("X2")));
}
