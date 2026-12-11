using System.Net;
using System.Net.Sockets;
using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>
/// A VISCA camera on a real UDP loopback socket: the only test double that exercises the
/// production <see cref="UdpViscaDatagramLink"/>. It answers the documented commands and both
/// position inquiries, and it is deliberately simple — no delays, drops or corruption, which the
/// in-process fake covers. It proves the socket, header, sequence and parsing agree end to end.
/// </summary>
internal sealed class LoopbackViscaCamera : IAsyncDisposable
{
    private readonly UdpClient _server;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _loop;

    public LoopbackViscaCamera()
    {
        _server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        Port = ((IPEndPoint)_server.Client.LocalEndPoint!).Port;
        _loop = Task.Run(() => ReceiveLoopAsync(_lifetime.Token));
    }

    public int Port { get; }

    public int Pan { get; private set; } = 0x0100;

    public int Tilt { get; private set; } = 0x0200;

    public int Zoom { get; private set; } = 0x1000;

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        _server.Dispose();

        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }

        _lifetime.Dispose();
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var result = await _server.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            Handle(result.Buffer, result.RemoteEndPoint);
        }
    }

    private void Handle(byte[] datagram, IPEndPoint remote)
    {
        if (!ViscaDatagram.TryReadHeader(datagram, out var type, out _, out var sequence))
        {
            return;
        }

        var payload = datagram[ViscaDatagram.HeaderLength..];

        if (type == ViscaPacketType.Inquiry)
        {
            byte[] reply = payload switch
            {
                [0x81, 0x09, 0x06, 0x12, 0xFF] =>
                    [0x90, 0x50, .. Nibbles(Pan), .. Nibbles(Tilt), 0xFF],
                [0x81, 0x09, 0x04, 0x47, 0xFF] =>
                    [0x90, 0x50, .. Nibbles(Zoom), 0xFF],
                _ => [0x90, 0x60, 0x02, 0xFF],
            };

            Send(reply, remote, sequence);
            return;
        }

        if (payload is [0x81, 0x01, 0x06, 0x02, _, _, ..])
        {
            Pan = Decode(payload[6..10]);
            Tilt = Decode(payload[10..14]);
        }
        else if (payload is [0x81, 0x01, 0x04, 0x47, ..])
        {
            Zoom = Decode(payload[4..8]);
        }

        _server.Send([0x90, 0x40, 0xFF], 3, remote);
        Send([0x90, 0x50, 0xFF], remote, sequence);
    }

    private void Send(byte[] payload, IPEndPoint remote, uint sequence)
    {
        var datagram = ViscaDatagram.Frame(ViscaPacketType.Reply, payload, sequence);
        _server.Send(datagram, datagram.Length, remote);
    }

    private static byte[] Nibbles(int value) =>
    [
        (byte)((value >> 12) & 0x0F),
        (byte)((value >> 8) & 0x0F),
        (byte)((value >> 4) & 0x0F),
        (byte)(value & 0x0F),
    ];

    private static int Decode(ReadOnlySpan<byte> nibbles) =>
        (nibbles[0] << 12) | (nibbles[1] << 8) | (nibbles[2] << 4) | nibbles[3];
}
