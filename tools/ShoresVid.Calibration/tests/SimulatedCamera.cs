using ShoresVid.Calibration.Visca;

namespace ShoresVid.Calibration.Tests;

/// <summary>
/// A camera that answers VISCA correctly over an in-process transport: it clamps absolute moves to
/// its mechanical limits, answers the position inquiries, and acknowledges every command. No socket
/// is opened and nothing leaves the test process. It exists so the live measurement path can be run
/// end to end and its packets compared with the dry run.
/// </summary>
internal sealed class SimulatedCamera : IViscaTransport
{
    public const int PanMin = -0x6A40;
    public const int PanMax = 0x6A40;
    public const int TiltMin = -0x4800;
    public const int TiltMax = 0x4800;
    public const int ZoomMax = 0x4000;

    private readonly Queue<byte[]?> _replies = new();

    public List<byte[]> Sent { get; } = new();

    public int Pan { get; private set; }
    public int Tilt { get; private set; }
    public int Zoom { get; private set; }

    public Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken)
    {
        var bytes = datagram.ToArray();
        Sent.Add(bytes);

        var payload = bytes[ViscaPacket.HeaderLength..];
        var sequence = ViscaPacket.Sequence(bytes);

        if (bytes[1] == (byte)ViscaPacketType.Inquiry)
        {
            _replies.Enqueue(Reply(sequence, InquiryReply(payload)));
            return Task.CompletedTask;
        }

        Apply(payload);
        _replies.Enqueue(Reply(sequence, [0x90, 0x41, 0xFF]));
        _replies.Enqueue(Reply(sequence, [0x90, 0x51, 0xFF]));
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        Task.FromResult(_replies.Count > 0 ? _replies.Dequeue() : null);

    public void Dispose()
    {
    }

    private byte[] InquiryReply(byte[] payload) => payload switch
    {
        [0x81, 0x09, 0x06, 0x12, 0xFF] =>
        [
            0x90, 0x50,
            Nibble(Pan, 12), Nibble(Pan, 8), Nibble(Pan, 4), Nibble(Pan, 0),
            Nibble(Tilt, 12), Nibble(Tilt, 8), Nibble(Tilt, 4), Nibble(Tilt, 0),
            0xFF,
        ],
        [0x81, 0x09, 0x04, 0x47, 0xFF] =>
        [
            0x90, 0x50,
            Nibble(Zoom, 12), Nibble(Zoom, 8), Nibble(Zoom, 4), Nibble(Zoom, 0),
            0xFF,
        ],
        _ => throw new InvalidOperationException(
            $"The simulated camera does not answer {ViscaPacket.Hex(payload)}."),
    };

    private void Apply(byte[] payload)
    {
        if (payload is [0x81, 0x01, 0x06, 0x02, _, _, ..])
        {
            // The calibration tool writes and reads positions as signed counts, so the simulator
            // decodes the 16-bit field the same way (unchecked (short)).
            Pan = Math.Clamp((int)unchecked((short)Decode(payload[6..10])), PanMin, PanMax);
            Tilt = Math.Clamp((int)unchecked((short)Decode(payload[10..14])), TiltMin, TiltMax);
            return;
        }

        if (payload is [0x81, 0x01, 0x04, 0x47, ..])
        {
            Zoom = Math.Clamp(Decode(payload[4..8]), 0, ZoomMax);
        }
    }

    private static int Decode(ReadOnlySpan<byte> nibbles) =>
        (nibbles[0] << 12) | (nibbles[1] << 8) | (nibbles[2] << 4) | nibbles[3];

    private static byte Nibble(int value, int shift) => (byte)((value >> shift) & 0x0F);

    private static byte[] Reply(uint sequence, byte[] payload) =>
        ViscaPacket.Frame(ViscaPacketType.Reply, payload, sequence);
}
