using System.Net;
using System.Net.Sockets;
using ShoresVid.Calibration.Visca;

namespace ShoresVid.Calibration.Visca;

/// <summary>One datagram in, at most one reply out. Implemented by UDP in production, a queue in tests.</summary>
public interface IViscaTransport : IDisposable
{
    Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken);

    /// <summary>Returns null when the timeout expires before a datagram arrives.</summary>
    Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class UdpViscaTransport : IViscaTransport
{
    public const int ViscaPort = 52381;

    private readonly UdpClient _client;

    public UdpViscaTransport(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address))
        {
            throw new ArgumentException($"'{ip}' is not an IP address.", nameof(ip));
        }

        _client = new UdpClient(address.AddressFamily);
        _client.Connect(address, ViscaPort);
    }

    public Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken) =>
        _client.SendAsync(datagram, cancellationToken).AsTask();

    public async Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            var result = await _client.ReceiveAsync(linked.Token).ConfigureAwait(false);
            return result.Buffer;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>
/// Correlates replies by the echoed sequence number, waits for ACK then completion on commands,
/// retries an unanswered datagram, and turns every failure into a diagnosis rather than a guess.
/// </summary>
public sealed class ViscaSession : IDisposable
{
    private readonly IViscaTransport _transport;
    private readonly uint _firstSequence;
    private uint _nextSequence;

    public ViscaSession(
        string ip,
        IViscaTransport transport,
        uint firstSequence = 1,
        TimeSpan? timeout = null,
        int attempts = 3)
    {
        Ip = ip;
        _transport = transport;
        _firstSequence = firstSequence;
        _nextSequence = firstSequence;
        Timeout = timeout ?? TimeSpan.FromMilliseconds(300);
        Attempts = attempts < 1
            ? throw new ArgumentOutOfRangeException(nameof(attempts))
            : attempts;
    }

    public string Ip { get; }

    public TimeSpan Timeout { get; }

    public int Attempts { get; }

    public async Task<ViscaReply> SendCommandAsync(
        byte[] payload,
        CancellationToken cancellationToken) =>
        await SendCommandAsync(payload, Timeout, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Sends a command and waits for completion using <paramref name="completionTimeout"/>;
    /// full-travel absolute moves take seconds, not the inquiry timeout.
    /// </summary>
    public async Task<ViscaReply> SendCommandAsync(
        byte[] payload,
        TimeSpan completionTimeout,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var sequence = _nextSequence++;
            await _transport
                .SendAsync(ViscaPacket.Command(payload, sequence), cancellationToken)
                .ConfigureAwait(false);

            var deadline = DateTime.UtcNow + completionTimeout;
            while (true)
            {
                var datagram = await ReceiveAsync(deadline, cancellationToken).ConfigureAwait(false);
                if (datagram is null)
                {
                    break;
                }

                switch (ViscaReplyParser.Parse(datagram, sequence))
                {
                    case ViscaReply.Stale:
                        continue;
                    case ViscaReply.Malformed malformed:
                        throw new ViscaFailure(
                            ViscaFailureKind.MalformedReply,
                            Ip,
                            $"Malformed VISCA reply from {Ip} after command {ViscaPacket.Hex(payload)}: {malformed.Reason}",
                            ViscaPacket.Hex(datagram));
                    case ViscaReply.Error error:
                        return error;
                    case ViscaReply.Completion completion:
                        return completion;
                    case ViscaReply.Ack:
                        continue;
                    default:
                        throw new ViscaFailure(
                            ViscaFailureKind.MalformedReply,
                            Ip,
                            $"Unexpected inquiry reply to command {ViscaPacket.Hex(payload)} from {Ip}.",
                            ViscaPacket.Hex(datagram));
                }
            }
        }

        throw NoReply($"command {ViscaPacket.Hex(payload)}");
    }

    /// <summary>
    /// Sends a move and waits only for acceptance: an ACK, a completion or an error. Firmware
    /// 6.2.04 does not reliably send a completion when the head actually travels, so a move's end
    /// must be confirmed by observing the camera's position (see MotionSettle), never by assuming
    /// the completion arrived. A timeout here means acceptance was not seen; the position poll
    /// that follows is the judge, so it is not an error on its own.
    /// </summary>
    public async Task SendMoveAsync(
        byte[] payload,
        TimeSpan acceptanceTimeout,
        CancellationToken cancellationToken)
    {
        var sequence = _nextSequence++;
        await _transport
            .SendAsync(ViscaPacket.Command(payload, sequence), cancellationToken)
            .ConfigureAwait(false);

        var deadline = DateTime.UtcNow + acceptanceTimeout;
        while (true)
        {
            var datagram = await ReceiveAsync(deadline, cancellationToken).ConfigureAwait(false);
            if (datagram is null)
            {
                return;
            }

            switch (ViscaReplyParser.Parse(datagram, sequence))
            {
                case ViscaReply.Stale:
                    continue;
                case ViscaReply.Malformed malformed:
                    throw new ViscaFailure(
                        ViscaFailureKind.MalformedReply,
                        Ip,
                        $"Malformed VISCA reply from {Ip} after move {ViscaPacket.Hex(payload)}: " +
                        malformed.Reason,
                        ViscaPacket.Hex(datagram));
                case ViscaReply.Error error:
                    throw new ViscaFailure(
                        ViscaFailureKind.CameraError,
                        Ip,
                        $"The camera at {Ip} rejected the move {ViscaPacket.Hex(payload)}: " +
                        error.Description,
                        ViscaPacket.Hex(datagram));
                case ViscaReply.Ack:
                case ViscaReply.Completion:
                    return;
                default:
                    // A reply to another outstanding inquiry; keep waiting for the move's answer.
                    continue;
            }
        }
    }

    /// <summary>
    /// Sends a command without waiting for ACK or completion. Used only for the latency probe,
    /// which must poll position while the move is still in flight.
    /// </summary>
    public async Task<uint> SendWithoutWaitingAsync(byte[] payload, CancellationToken cancellationToken)
    {
        var sequence = _nextSequence++;
        await _transport
            .SendAsync(ViscaPacket.Command(payload, sequence), cancellationToken)
            .ConfigureAwait(false);
        return sequence;
    }

    public async Task<ViscaReply.PanTiltPosition> ReadPanTiltAsync(CancellationToken cancellationToken)
    {
        var reply = await RequestAsync(
            ViscaCommands.PanTiltPositionInquiry(),
            "pan/tilt position inquiry",
            r => r is ViscaReply.PanTiltPosition,
            cancellationToken).ConfigureAwait(false);
        return (ViscaReply.PanTiltPosition)reply;
    }

    public async Task<ushort> ReadZoomAsync(CancellationToken cancellationToken)
    {
        var reply = await RequestAsync(
            ViscaCommands.ZoomPositionInquiry(),
            "zoom position inquiry",
            r => r is ViscaReply.ZoomPosition,
            cancellationToken).ConfigureAwait(false);
        return ((ViscaReply.ZoomPosition)reply).Position;
    }

    private async Task<ViscaReply> RequestAsync(
        byte[] payload,
        string what,
        Func<ViscaReply, bool> accepts,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var sequence = _nextSequence++;
            await _transport
                .SendAsync(ViscaPacket.Inquiry(payload, sequence), cancellationToken)
                .ConfigureAwait(false);

            var deadline = DateTime.UtcNow + Timeout;
            while (true)
            {
                var datagram = await ReceiveAsync(deadline, cancellationToken).ConfigureAwait(false);
                if (datagram is null)
                {
                    break;
                }

                var reply = ViscaReplyParser.Parse(datagram, sequence);
                switch (reply)
                {
                    case ViscaReply.Stale:
                        continue;
                    case ViscaReply.Malformed malformed:
                        throw new ViscaFailure(
                            ViscaFailureKind.MalformedReply,
                            Ip,
                            $"Malformed VISCA reply to the {what} from {Ip}: {malformed.Reason}",
                            ViscaPacket.Hex(datagram));
                    case ViscaReply.Error error:
                        throw new ViscaFailure(
                            ViscaFailureKind.CameraError,
                            Ip,
                            $"The camera at {Ip} rejected the {what}: {error.Description}",
                            ViscaPacket.Hex(datagram));
                    default:
                        if (accepts(reply))
                        {
                            return reply;
                        }

                        // ACK/completion or a reply to the other inquiry: keep waiting for ours.
                        continue;
                }
            }
        }

        throw NoReply(what);
    }

    private async Task<byte[]?> ReceiveAsync(DateTime deadline, CancellationToken cancellationToken)
    {
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return null;
        }

        return await _transport.ReceiveAsync(remaining, cancellationToken).ConfigureAwait(false);
    }

    private ViscaFailure NoReply(string what) =>
        new(
            ViscaFailureKind.NoReply,
            Ip,
            $"No VISCA reply from {Ip} to the {what} after {Attempts} attempt(s) " +
            $"at {Timeout.TotalMilliseconds:0} ms each (UDP 52381).",
            $"Sequence numbers {_firstSequence}-{_nextSequence - 1} were sent.");

    public void Dispose() => _transport.Dispose();
}
