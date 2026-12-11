using ShoresVid.Calibration.Visca;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class ViscaSessionTests
{
    [Fact]
    public async Task Command_waits_for_ack_then_completion()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x41, 0xFF));
        transport.Enqueue(Reply(1, 0x90, 0x51, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        var reply = await session.SendCommandAsync(ViscaCommands.ZoomAbsolute(0x4000), CancellationToken.None);

        Assert.Equal(new ViscaReply.Completion(1), reply);
        Assert.Single(transport.Sent);
        Assert.Equal(0x01, transport.Sent[0][0]);
        Assert.Equal(0x00, transport.Sent[0][1]);
        Assert.Equal(1u, ViscaPacket.Sequence(transport.Sent[0]));
    }

    [Fact]
    public async Task Command_returns_the_camera_error_instead_of_retrying()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x60, 0x03, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        var reply = await session.SendCommandAsync(ViscaCommands.ZoomAbsolute(0x4000), CancellationToken.None);

        var error = Assert.IsType<ViscaReply.Error>(reply);
        Assert.Equal(0x03, error.Code);
        Assert.Single(transport.Sent);
    }

    [Fact]
    public async Task Inquiry_ignores_a_stale_reply_and_accepts_the_matching_one()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(42, 0x90, 0x50, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0xFF));
        transport.Enqueue(Reply(1, 0x90, 0x50, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        var reply = await session.ReadPanTiltAsync(CancellationToken.None);

        Assert.Equal(new ViscaReply.PanTiltPosition(0x1234, 0x5678), reply);
        Assert.Single(transport.Sent);
        Assert.Equal(0x10, transport.Sent[0][1]);
    }

    [Fact]
    public async Task No_reply_is_a_loud_failure_after_the_configured_attempts()
    {
        var transport = new FakeTransport();
        var session = new ViscaSession(
            "192.0.2.10",
            transport,
            timeout: TimeSpan.FromMilliseconds(5),
            attempts: 3);

        var failure = await Assert.ThrowsAsync<ViscaFailure>(() =>
            session.ReadZoomAsync(CancellationToken.None));

        Assert.Equal(ViscaFailureKind.NoReply, failure.Kind);
        Assert.Equal(3, transport.Sent.Count);
        Assert.Contains("192.0.2.10", failure.Message);
    }

    [Fact]
    public async Task A_malformed_reply_fails_loudly_with_the_reason()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x50, 0x01, 0x02, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        var failure = await Assert.ThrowsAsync<ViscaFailure>(() =>
            session.ReadPanTiltAsync(CancellationToken.None));

        Assert.Equal(ViscaFailureKind.MalformedReply, failure.Kind);
        Assert.Contains("payload", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Each_datagram_gets_a_new_sequence_number()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x50, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xFF));
        transport.Enqueue(Reply(2, 0x90, 0x50, 0x04, 0x00, 0x00, 0x00, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        await session.ReadPanTiltAsync(CancellationToken.None);
        await session.ReadZoomAsync(CancellationToken.None);

        Assert.Equal(1u, ViscaPacket.Sequence(transport.Sent[0]));
        Assert.Equal(2u, ViscaPacket.Sequence(transport.Sent[1]));
    }

    [Fact]
    public async Task Move_returns_on_the_ack_without_waiting_for_a_completion()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x41, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        // Firmware 6.2.04 may never send the completion; the runner settles on the position instead.
        await session.SendMoveAsync(
            ViscaCommands.ZoomAbsolute(0x4000),
            TimeSpan.FromMilliseconds(50),
            CancellationToken.None);

        Assert.Single(transport.Sent);
    }

    [Fact]
    public async Task Move_surfaces_a_camera_error_instead_of_moving_on()
    {
        var transport = new FakeTransport();
        transport.Enqueue(Reply(1, 0x90, 0x60, 0x02, 0xFF));
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(50));

        var failure = await Assert.ThrowsAsync<ViscaFailure>(() =>
            session.SendMoveAsync(
                ViscaCommands.ZoomAbsolute(0x4000),
                TimeSpan.FromMilliseconds(50),
                CancellationToken.None));

        Assert.Equal(ViscaFailureKind.CameraError, failure.Kind);
        Assert.Contains("Syntax error", failure.Message);
    }

    [Fact]
    public async Task Move_without_an_acceptance_reply_leaves_the_judgement_to_the_position_poll()
    {
        var transport = new FakeTransport();
        var session = new ViscaSession("192.0.2.10", transport, timeout: TimeSpan.FromMilliseconds(5));

        await session.SendMoveAsync(
            ViscaCommands.ZoomAbsolute(0x4000),
            TimeSpan.FromMilliseconds(5),
            CancellationToken.None);

        Assert.Single(transport.Sent);
    }

    private static byte[] Reply(uint sequence, params byte[] payload) =>
        ViscaPacket.Frame(ViscaPacketType.Reply, payload, sequence);

    private sealed class FakeTransport : IViscaTransport
    {
        private readonly Queue<byte[]?> _replies = new();

        public List<byte[]> Sent { get; } = new();

        public void Enqueue(byte[]? datagram) => _replies.Enqueue(datagram);

        public Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken)
        {
            Sent.Add(datagram.ToArray());
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(_replies.Count > 0 ? _replies.Dequeue() : null);

        public void Dispose()
        {
        }
    }
}
