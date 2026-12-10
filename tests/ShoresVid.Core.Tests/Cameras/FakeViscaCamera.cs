using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Cameras;

internal sealed record SentDatagram(byte[] Bytes, ViscaPacketType Type, uint Sequence, DateTimeOffset At)
{
    public byte[] Payload => Bytes[ViscaDatagram.HeaderLength..];
}

/// <summary>
/// A camera on the other side of the datagram seam. It answers the documented commands and both
/// position inquiries with the research note's four-nibble hypothesis, and can be told to delay,
/// drop, corrupt or refuse (buffer full) — the four wire behaviours the transport must survive.
/// No socket is opened.
/// </summary>
internal sealed class FakeViscaCamera : IViscaDatagramLink
{
    private readonly Lock _gate = new();
    private readonly List<SentDatagram> _sent = [];
    private readonly List<ScheduledReply> _scheduled = [];
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private readonly CancellationTokenSource _lifetime = new();

    private int _openFailuresRemaining;
    private int _dropNextCommands;
    private int _dropNextCompletions;
    private int _inquiriesOutstanding;
    private int _maxInquiriesOutstanding;

    public int Pan { get; set; } = 0x0100;
    public int Tilt { get; set; } = 0x0200;
    public int Zoom { get; set; } = 0x1000;

    /// <summary>Every reply is held this long before the transport can receive it.</summary>
    public TimeSpan ResponseDelay { get; set; }

    /// <summary>Extra delay between ACK and completion.</summary>
    public TimeSpan CompletionDelay { get; set; }

    /// <summary>No replies at all: the camera is unreachable but the socket sends fine.</summary>
    public bool Silent { get; set; }

    /// <summary>The next N commands are lost before the camera sees them; inquiries still answer.</summary>
    public int DropNextCommands
    {
        get => _dropNextCommands;
        set => _dropNextCommands = value;
    }

    /// <summary>The next N commands are executed but never complete; the ACK still arrives.</summary>
    public int DropNextCompletions
    {
        get => _dropNextCompletions;
        set => _dropNextCompletions = value;
    }

    /// <summary>The next command's first reply is a malformed datagram; no completion follows.</summary>
    public bool CorruptNextReply { get; set; }

    /// <summary>The next position inquiry is answered with a malformed datagram.</summary>
    public bool CorruptNextInquiryReply { get; set; }

    /// <summary>The next command is answered under a different sequence number.</summary>
    public bool MisSequenceNextReply { get; set; }

    /// <summary>Refuses the next command with this VISCA error code and does not move the camera.</summary>
    public byte? ErrorCodeNextCommand { get; set; }

    /// <summary>The most inquiries that were ever unanswered at the same moment (must stay 1).</summary>
    public int MaxConcurrentInquiries
    {
        get
        {
            lock (_gate)
            {
                return _maxInquiriesOutstanding;
            }
        }
    }

    /// <summary>The next command is refused with 90 60 03 (buffer full) and does not move the camera.</summary>
    public bool BufferFullNextCommand { get; set; }

    /// <summary>Position inquiries are ignored; commands still answer.</summary>
    public bool IgnoreInquiries { get; set; }

    /// <summary>Open fails this many times with a socket error before it succeeds.</summary>
    public int OpenFailuresRemaining
    {
        get => _openFailuresRemaining;
        set => _openFailuresRemaining = value;
    }

    public bool AlwaysFailToOpen { get; set; }

    /// <summary>The next N receives throw a socket error, as a poisoned connected UDP socket can.</summary>
    public int ReceiveFailuresRemaining { get; set; }

    public int OpenCalls { get; private set; }

    public IReadOnlyList<SentDatagram> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public IReadOnlyList<SentDatagram> Commands => Sent.Where(d => d.Type == ViscaPacketType.Command).ToArray();

    public IReadOnlyList<SentDatagram> Inquiries => Sent.Where(d => d.Type == ViscaPacketType.Inquiry).ToArray();

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        if (AlwaysFailToOpen || OpenFailuresRemaining > 0)
        {
            if (OpenFailuresRemaining > 0)
            {
                OpenFailuresRemaining--;
            }

            throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostUnreachable);
        }

        OpenCalls++;
        return Task.CompletedTask;
    }

    public Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken)
    {
        var bytes = datagram.ToArray();
        if (!ViscaDatagram.TryReadHeader(bytes, out var type, out _, out var sequence))
        {
            return Task.CompletedTask;
        }

        lock (_gate)
        {
            var sent = new SentDatagram(bytes, type, sequence, DateTimeOffset.UtcNow);
            _sent.Add(sent);

            if (Silent)
            {
                return Task.CompletedTask;
            }

            if (type == ViscaPacketType.Inquiry)
            {
                if (!IgnoreInquiries)
                {
                    _inquiriesOutstanding++;
                    _maxInquiriesOutstanding = Math.Max(_maxInquiriesOutstanding, _inquiriesOutstanding);

                    if (CorruptNextInquiryReply)
                    {
                        CorruptNextInquiryReply = false;
                        Schedule(
                            Frame(sequence, [0x90, 0x50, 0x00, 0xFF]),
                            ResponseDelay,
                            answersInquiry: true);
                    }
                    else
                    {
                        Schedule(MakeInquiryReply(bytes, sequence), ResponseDelay, answersInquiry: true);
                    }
                }

                return Task.CompletedTask;
            }

            HandleCommand(bytes, sequence);
        }

        return Task.CompletedTask;
    }

    public async Task<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (ReceiveFailuresRemaining > 0)
        {
            ReceiveFailuresRemaining--;
            throw new System.Net.Sockets.SocketException(
                (int)System.Net.Sockets.SocketError.ConnectionReset);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan? wait = null;
            lock (_gate)
            {
                if (_scheduled.Count > 0)
                {
                    var next = _scheduled[0];
                    var now = DateTimeOffset.UtcNow;
                    if (next.Due <= now)
                    {
                        _scheduled.RemoveAt(0);
                        if (next.AnswersInquiry)
                        {
                            _inquiriesOutstanding = Math.Max(0, _inquiriesOutstanding - 1);
                        }

                        return next.Bytes;
                    }

                    wait = next.Due - now;
                }
            }

            if (wait is null)
            {
                await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _signal.WaitAsync(wait.Value, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public void Close()
    {
        // Nothing to close: the fake has no socket.
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _signal.Release();
        _lifetime.Dispose();
        _signal.Dispose();
    }

    private void HandleCommand(byte[] bytes, uint sequence)
    {
        var payload = bytes[ViscaDatagram.HeaderLength..];

        if (BufferFullNextCommand)
        {
            BufferFullNextCommand = false;
            Schedule(Frame(sequence, [0x90, 0x60, 0x03, 0xFF]), ResponseDelay);
            return;
        }

        if (ErrorCodeNextCommand is { } errorCode)
        {
            ErrorCodeNextCommand = null;
            Schedule(Frame(sequence, [0x90, 0x60, errorCode, 0xFF]), ResponseDelay);
            return;
        }

        if (DropNextCommands > 0)
        {
            DropNextCommands--;
            return;
        }

        Apply(payload);

        if (CorruptNextReply)
        {
            CorruptNextReply = false;
            Schedule(Frame(sequence, [0x90, 0x50, 0x00, 0xFF]), ResponseDelay);
            return;
        }

        if (MisSequenceNextReply)
        {
            MisSequenceNextReply = false;
            var otherSequence = sequence + 1000;
            Schedule(Frame(otherSequence, [0x90, 0x40, 0xFF]), ResponseDelay);
            Schedule(Frame(otherSequence, [0x90, 0x50, 0xFF]), ResponseDelay + CompletionDelay);
            return;
        }

        Schedule(Frame(sequence, [0x90, 0x40, 0xFF]), ResponseDelay);

        if (DropNextCompletions > 0)
        {
            DropNextCompletions--;
            return;
        }

        Schedule(
            Frame(sequence, [0x90, 0x50, 0xFF]),
            ResponseDelay + CompletionDelay);
    }

    private void Apply(byte[] payload)
    {
        if (payload is [0x81, 0x01, 0x06, 0x02, _, _, ..])
        {
            Pan = Decode(payload[6..10]);
            Tilt = Decode(payload[10..14]);
            return;
        }

        if (payload is [0x81, 0x01, 0x04, 0x47, ..])
        {
            Zoom = Decode(payload[4..8]);
        }
    }

    private byte[] MakeInquiryReply(byte[] bytes, uint sequence)
    {
        var payload = bytes[ViscaDatagram.HeaderLength..];
        return payload switch
        {
            [0x81, 0x09, 0x06, 0x12, 0xFF] => Frame(sequence,
            [
                0x90, 0x50,
                Nibble(Pan, 12), Nibble(Pan, 8), Nibble(Pan, 4), Nibble(Pan, 0),
                Nibble(Tilt, 12), Nibble(Tilt, 8), Nibble(Tilt, 4), Nibble(Tilt, 0),
                0xFF,
            ]),
            [0x81, 0x09, 0x04, 0x47, 0xFF] => Frame(sequence,
            [
                0x90, 0x50,
                Nibble(Zoom, 12), Nibble(Zoom, 8), Nibble(Zoom, 4), Nibble(Zoom, 0),
                0xFF,
            ]),
            _ => Frame(sequence, [0x90, 0x60, 0x02, 0xFF]),
        };
    }

    private void Schedule(byte[] bytes, TimeSpan delay, bool answersInquiry = false)
    {
        var due = DateTimeOffset.UtcNow + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay);
        _scheduled.Add(new ScheduledReply(due, bytes, answersInquiry));
        _scheduled.Sort((left, right) => left.Due.CompareTo(right.Due));
        _signal.Release();
    }

    private static byte[] Frame(uint sequence, byte[] payload) =>
        ViscaDatagram.Frame(ViscaPacketType.Reply, payload, sequence);

    private static int Decode(ReadOnlySpan<byte> nibbles) =>
        (nibbles[0] << 12) | (nibbles[1] << 8) | (nibbles[2] << 4) | nibbles[3];

    private static byte Nibble(int value, int shift) => (byte)((value >> shift) & 0x0F);

    private readonly record struct ScheduledReply(DateTimeOffset Due, byte[] Bytes, bool AnswersInquiry);
}
