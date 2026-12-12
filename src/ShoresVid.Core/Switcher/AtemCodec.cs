using System.Buffers.Binary;
using System.Text;

namespace ShoresVid.Core.Switcher;

/// <summary>The five flag bits at the top of the first 16-bit word of a BMDP packet.</summary>
[Flags]
public enum AtemPacketFlags : byte
{
    None = 0,
    AckRequest = 0x01,
    NewSessionId = 0x02,
    IsRetransmit = 0x04,
    RetransmitRequest = 0x08,
    AckReply = 0x10,
}

/// <summary>The 12-byte BMDP packet header.</summary>
public readonly record struct AtemHeader(
    AtemPacketFlags Flags,
    ushort SessionId,
    ushort AckedPacketId,
    ushort RetransmitPacketId,
    ushort Reserved,
    ushort PacketId);

/// <summary>One command block: a four-character name and its data bytes.</summary>
public sealed record AtemCommand(string Name, byte[] Data);

/// <summary>A decoded BMDP datagram.</summary>
public sealed record AtemPacket(
    AtemHeader Header,
    byte[] Payload,
    IReadOnlyList<AtemCommand> Commands);

/// <summary>
/// The BMDP wire format used by the ATEM: a 12-byte packet header followed by
/// back-to-back command blocks. Clean-room implementation from the public
/// description in docs/research/atem-bmdp.md.
/// </summary>
public static class AtemCodec
{
    public const int HeaderLength = 12;
    public const int CommandHeaderLength = 8;
    public const int MaxPacketLength = 0x07FF;

    private const byte HandshakeHello = 0x01;
    private const byte HandshakeAccepted = 0x02;
    private const byte HandshakeRestart = 0x04;

    /// <summary>The SYN a controller sends to open a session.</summary>
    public static byte[] EncodeHandshake(ushort sessionId) =>
        EncodePacket(
            AtemPacketFlags.NewSessionId,
            sessionId,
            ackedPacketId: 0,
            packetId: 0,
            [HandshakeHello, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);

    /// <summary>
    /// An ACK for the packet numbered <paramref name="ackedPacketId"/>.
    /// The empty packet that closes the initial state dump gets the special
    /// reserved value 0x61.
    /// </summary>
    public static byte[] EncodeAck(ushort sessionId, ushort ackedPacketId, bool endOfInitialDump = false) =>
        EncodePacket(
            AtemPacketFlags.AckReply,
            sessionId,
            ackedPacketId,
            packetId: 0,
            [],
            reserved: endOfInitialDump ? (ushort)0x61 : (ushort)0);

    /// <summary>An empty reliable packet; the switcher answers with an ACK.</summary>
    public static byte[] EncodeKeepAlive(ushort sessionId, ushort packetId) =>
        EncodePacket(AtemPacketFlags.AckRequest, sessionId, ackedPacketId: 0, packetId, []);

    public static byte[] EncodePacket(
        AtemPacketFlags flags,
        ushort sessionId,
        ushort ackedPacketId,
        ushort packetId,
        ReadOnlySpan<byte> payload,
        ushort reserved = 0)
    {
        var length = HeaderLength + payload.Length;
        if (length > MaxPacketLength)
        {
            throw new ArgumentException(
                $"A BMDP packet is at most {MaxPacketLength} bytes; this one is {length}.",
                nameof(payload));
        }

        var bytes = new byte[length];
        BinaryPrimitives.WriteUInt16BigEndian(
            bytes,
            (ushort)(((byte)flags << 11) | length));
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), sessionId);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), ackedPacketId);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(6), 0);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(8), reserved);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(10), packetId);
        payload.CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }

    /// <summary>Encodes one command block, padding its data to a four-byte boundary.</summary>
    public static byte[] EncodeCommand(string name, ReadOnlySpan<byte> data)
    {
        if (name.Length != 4)
        {
            throw new ArgumentException("A BMDP command name is exactly four characters.", nameof(name));
        }

        var paddedDataLength = (data.Length + 3) & ~3;
        var commandLength = CommandHeaderLength + paddedDataLength;
        var bytes = new byte[commandLength];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)commandLength);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), 0);
        Encoding.ASCII.GetBytes(name, bytes.AsSpan(4, 4));
        data.CopyTo(bytes.AsSpan(CommandHeaderLength));
        return bytes;
    }

    public static bool TryDecodePacket(
        ReadOnlySpan<byte> datagram,
        out AtemPacket? packet,
        out string? error)
    {
        packet = null;

        if (datagram.Length < HeaderLength)
        {
            error = $"a BMDP packet is at least {HeaderLength} bytes; received {datagram.Length}.";
            return false;
        }

        var firstWord = BinaryPrimitives.ReadUInt16BigEndian(datagram);
        var declaredLength = firstWord & MaxPacketLength;
        if (declaredLength != datagram.Length)
        {
            error = $"the header declares {declaredLength} bytes; received {datagram.Length}.";
            return false;
        }

        var header = new AtemHeader(
            (AtemPacketFlags)(byte)(firstWord >> 11),
            BinaryPrimitives.ReadUInt16BigEndian(datagram[2..]),
            BinaryPrimitives.ReadUInt16BigEndian(datagram[4..]),
            BinaryPrimitives.ReadUInt16BigEndian(datagram[6..]),
            BinaryPrimitives.ReadUInt16BigEndian(datagram[8..]),
            BinaryPrimitives.ReadUInt16BigEndian(datagram[10..]));

        var payload = datagram[HeaderLength..].ToArray();
        if (header.Flags.HasFlag(AtemPacketFlags.NewSessionId))
        {
            // A handshake reply carries an 8-byte status payload, not command blocks.
            packet = new AtemPacket(header, payload, []);
            error = null;
            return true;
        }

        if (!TryDecodeCommands(payload, out var commands, out error))
        {
            return false;
        }

        packet = new AtemPacket(header, payload, commands);
        error = null;
        return true;
    }

    /// <summary>True when the packet is the switcher's reply to a handshake.</summary>
    public static bool TryReadHandshakeReply(AtemPacket packet, out byte status)
    {
        status = 0;
        if (!packet.Header.Flags.HasFlag(AtemPacketFlags.NewSessionId) ||
            packet.Payload.Length < 8)
        {
            return false;
        }

        status = packet.Payload[0];
        return true;
    }

    /// <summary>True when the switcher accepted the session.</summary>
    public static bool IsAcceptedHandshake(byte status) => status == HandshakeAccepted;

    /// <summary>True when the switcher asked the controller to start over.</summary>
    public static bool IsRestartHandshake(byte status) => status == HandshakeRestart;

    /// <summary>Name of the empty command block that closes the initial state dump.</summary>
    public const string InitialDumpCompleteCommand = "InCm";

    public static bool TryReadProgramInput(AtemCommand command, out int mixEffect, out int source) =>
        TryReadInput(command, "PrgI", out mixEffect, out source);

    public static bool TryReadPreviewInput(AtemCommand command, out int mixEffect, out int source) =>
        TryReadInput(command, "PrvI", out mixEffect, out source);

    public static bool TryReadTransitionPosition(
        AtemCommand command,
        out int mixEffect,
        out bool inTransition)
    {
        mixEffect = -1;
        inTransition = false;

        if (command.Name != "TrPs" || command.Data.Length < 2)
        {
            return false;
        }

        mixEffect = command.Data[0];
        inTransition = (command.Data[1] & 0x01) != 0;
        return true;
    }

    private static bool TryReadInput(
        AtemCommand command,
        string expectedName,
        out int mixEffect,
        out int source)
    {
        mixEffect = -1;
        source = -1;

        if (command.Name != expectedName || command.Data.Length < 4)
        {
            return false;
        }

        mixEffect = command.Data[0];
        source = BinaryPrimitives.ReadUInt16BigEndian(command.Data.AsSpan(2, 2));
        return true;
    }

    private static bool TryDecodeCommands(
        ReadOnlySpan<byte> payload,
        out IReadOnlyList<AtemCommand> commands,
        out string? error)
    {
        var decoded = new List<AtemCommand>();
        commands = decoded;
        error = null;

        var offset = 0;
        while (offset < payload.Length)
        {
            if (payload.Length - offset < CommandHeaderLength)
            {
                error = $"a command header runs past the packet at byte {offset}.";
                return false;
            }

            var commandLength = BinaryPrimitives.ReadUInt16BigEndian(payload[offset..]);
            if (commandLength < CommandHeaderLength)
            {
                error = $"a command at byte {offset} declares {commandLength} bytes.";
                return false;
            }

            if (commandLength > payload.Length - offset)
            {
                error = $"a command at byte {offset} declares {commandLength} bytes but only {payload.Length - offset} remain.";
                return false;
            }

            var nameBytes = payload.Slice(offset + 4, 4);
            foreach (var value in nameBytes)
            {
                if (value < 0x20 || value > 0x7E)
                {
                    error = $"a command at byte {offset} has a non-printable name.";
                    return false;
                }
            }

            decoded.Add(new AtemCommand(
                Encoding.ASCII.GetString(nameBytes),
                payload.Slice(offset + CommandHeaderLength, commandLength - CommandHeaderLength).ToArray()));
            offset += commandLength;
        }

        return true;
    }
}
