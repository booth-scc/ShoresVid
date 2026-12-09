using System.Buffers.Binary;

namespace ShoresVid.Calibration.Visca;

/// <summary>
/// The 8-byte VISCA-over-IP header. Byte 0 is the vendor version (0x01), byte 1 the packet
/// type, bytes 2-3 the payload length (big-endian, excluding the header) and bytes 4-7 the
/// 32-bit sequence number, which the camera echoes in every reply.
/// </summary>
public enum ViscaPacketType : byte
{
    Command = 0x00,
    Inquiry = 0x10,
    Reply = 0x11,
}

public static class ViscaPacket
{
    public const int HeaderLength = 8;
    public const byte Version = 0x01;

    public static byte[] Frame(ViscaPacketType type, ReadOnlySpan<byte> payload, uint sequence)
    {
        if (payload.Length > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "VISCA payload does not fit a 16-bit length.");
        }

        var datagram = new byte[HeaderLength + payload.Length];
        datagram[0] = Version;
        datagram[1] = (byte)type;
        BinaryPrimitives.WriteUInt16BigEndian(datagram.AsSpan(2, 2), (ushort)payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(datagram.AsSpan(4, 4), sequence);
        payload.CopyTo(datagram.AsSpan(HeaderLength));
        return datagram;
    }

    public static byte[] Command(ReadOnlySpan<byte> payload, uint sequence) =>
        Frame(ViscaPacketType.Command, payload, sequence);

    public static byte[] Inquiry(ReadOnlySpan<byte> payload, uint sequence) =>
        Frame(ViscaPacketType.Inquiry, payload, sequence);

    public static ushort PayloadLength(ReadOnlySpan<byte> datagram)
    {
        if (datagram.Length < 4)
        {
            throw new ArgumentException("Datagram is shorter than the VISCA header.", nameof(datagram));
        }

        return BinaryPrimitives.ReadUInt16BigEndian(datagram[2..4]);
    }

    public static uint Sequence(ReadOnlySpan<byte> datagram)
    {
        if (datagram.Length < HeaderLength)
        {
            throw new ArgumentException("Datagram is shorter than the VISCA header.", nameof(datagram));
        }

        return BinaryPrimitives.ReadUInt32BigEndian(datagram[4..8]);
    }

    public static bool IsReply(ReadOnlySpan<byte> datagram) =>
        datagram.Length >= HeaderLength && datagram[0] == Version && datagram[1] == (byte)ViscaPacketType.Reply;

    public static string Hex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        return string.Join(" ", bytes.ToArray().Select(b => b.ToString("X2")));
    }
}
