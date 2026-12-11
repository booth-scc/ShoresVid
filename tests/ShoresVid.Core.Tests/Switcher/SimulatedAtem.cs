using System.Net;
using System.Net.Sockets;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

/// <summary>
/// A loopback ATEM that speaks the same BMDP packets as the real switcher for the subset
/// ShoresVid reads: handshake, state dump, program/preview, transition position, ACKs.
/// Tests drive it to go silent, send malformed bytes or skip the dump.
/// </summary>
internal sealed class SimulatedAtem : IAsyncDisposable
{
    private readonly UdpClient _socket;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly Lock _gate = new();

    private IPEndPoint? _client;
    private ushort _sessionId;
    private ushort _packetId;
    private int _program = 3;
    private int _preview = 4;
    private bool _inTransition;
    private bool _awaitingDump;
    private int _handshakeCount;
    private bool _silent;

    public SimulatedAtem()
    {
        _socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        Port = ((IPEndPoint)_socket.Client.LocalEndPoint!).Port;
        _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    public int Port { get; }

    public int HandshakeCount
    {
        get
        {
            lock (_gate)
            {
                return _handshakeCount;
            }
        }
    }

    /// <summary>When set, every packet from the client is dropped: no hello, no dump, no ACKs.</summary>
    public bool Silent
    {
        get
        {
            lock (_gate)
            {
                return _silent;
            }
        }
        set
        {
            lock (_gate)
            {
                _silent = value;
            }
        }
    }

    public bool AutoAck { get; set; } = true;

    /// <summary>Send the initial PrgI/PrvI/TrPs/InCm dump when the client ACKs the hello.</summary>
    public bool AutoDump { get; set; } = true;

    /// <summary>Send only PrgI (and the closing empty packet); the preview input stays unknown.</summary>
    public bool AutoDumpProgramOnly { get; set; }

    /// <summary>
    /// Mimic the described switcher behaviour where the hello reply echoes the client's
    /// temporary session id and the assigned id only appears on the first state packet.
    /// </summary>
    public bool EchoTemporarySessionIdInHello { get; set; }

    public void SendProgram(int source)
    {
        lock (_gate)
        {
            _program = source;
            SendCommandLocked("PrgI", [0x00, 0x00, (byte)(source >> 8), (byte)source]);
        }
    }

    public void SendPreview(int source)
    {
        lock (_gate)
        {
            _preview = source;
            SendCommandLocked(
                "PrvI",
                [0x00, 0x00, (byte)(source >> 8), (byte)source, 0x00, 0x0A, 0x13, 0x01]);
        }
    }

    public void SendTransition(bool inTransition)
    {
        lock (_gate)
        {
            _inTransition = inTransition;
            SendCommandLocked(
                "TrPs",
                [0x00, (byte)(inTransition ? 1 : 0), 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        }
    }

    public void SendMalformed(byte[] bytes) => SendRaw(bytes);

    /// <summary>A structurally valid packet whose PrgI body is too short to decode.</summary>
    public void SendTruncatedProgram()
    {
        lock (_gate)
        {
            var command = new byte[]
            {
                0x00, 0x0A, // command length 10 including the header
                0x00, 0x00,
                0x50, 0x72, 0x67, 0x49, // "PrgI"
                0x00, 0x03, // only two data bytes; a source needs four
            };
            _packetId++;
            SendLocked(AtemCodec.EncodePacket(
                AtemPacketFlags.AckRequest,
                _sessionId,
                ackedPacketId: 0,
                _packetId,
                command));
        }
    }

    public void SendRaw(byte[] bytes)
    {
        lock (_gate)
        {
            if (_client is null)
            {
                return;
            }

            _socket.Send(bytes, bytes.Length, _client);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _socket.Dispose();
        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _socket.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                return;
            }

            Handle(result.Buffer, result.RemoteEndPoint);
        }
    }

    private void Handle(byte[] datagram, IPEndPoint remote)
    {
        lock (_gate)
        {
            if (_silent || !AtemCodec.TryDecodePacket(datagram, out var packet, out _))
            {
                return;
            }

            if (packet!.Header.Flags.HasFlag(AtemPacketFlags.NewSessionId))
            {
                _client = remote;
                _handshakeCount++;
                _sessionId = (ushort)(0x8000 | _handshakeCount);
                _packetId = 0;
                _awaitingDump = true;
                var helloSessionId = EchoTemporarySessionIdInHello
                    ? packet.Header.SessionId
                    : _sessionId;
                SendLocked(AtemCodec.EncodePacket(
                    AtemPacketFlags.NewSessionId,
                    helloSessionId,
                    ackedPacketId: 0,
                    packetId: 0,
                    [0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]));
                return;
            }

            if (packet.Header.Flags.HasFlag(AtemPacketFlags.AckReply))
            {
                if (_awaitingDump)
                {
                    _awaitingDump = false;
                    if (AutoDump)
                    {
                        SendDumpLocked();
                    }
                }

                return;
            }

            if (packet.Header.Flags.HasFlag(AtemPacketFlags.AckRequest) && AutoAck)
            {
                SendLocked(AtemCodec.EncodeAck(_sessionId, packet.Header.PacketId));
            }
        }
    }

    private void SendDumpLocked()
    {
        var payload = new List<byte>();
        payload.AddRange(AtemCodec.EncodeCommand("PrgI", [0x00, 0x00, 0x00, (byte)_program]));
        if (!AutoDumpProgramOnly)
        {
            payload.AddRange(AtemCodec.EncodeCommand(
                "PrvI",
                [0x00, 0x00, 0x00, (byte)_preview, 0x00, 0x0A, 0x13, 0x01]));
            payload.AddRange(AtemCodec.EncodeCommand(
                "TrPs",
                [0x00, (byte)(_inTransition ? 1 : 0), 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]));
            payload.AddRange(AtemCodec.EncodeCommand("InCm", [0x01, 0x00, 0x00, 0x00]));
        }

        SendPayloadLocked(payload.ToArray());
        SendPayloadLocked([]);
    }

    private void SendCommandLocked(string name, byte[] data) =>
        SendPayloadLocked(AtemCodec.EncodeCommand(name, data));

    private void SendPayloadLocked(byte[] payload)
    {
        if (_client is null)
        {
            return;
        }

        _packetId++;
        SendLocked(AtemCodec.EncodePacket(
            AtemPacketFlags.AckRequest,
            _sessionId,
            ackedPacketId: 0,
            _packetId,
            payload));
    }

    private void SendLocked(byte[] bytes)
    {
        if (_client is not null)
        {
            _socket.Send(bytes, bytes.Length, _client);
        }
    }
}
