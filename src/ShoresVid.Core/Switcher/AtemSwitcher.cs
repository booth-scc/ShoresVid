using System.Net;
using System.Net.Sockets;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Switcher;

/// <summary>
/// Reads Live and Next from a Blackmagic ATEM over the BMDP protocol on UDP 9910. It only
/// reads: it never puts an input on air and it never transitions. A dropped packet, a failed
/// handshake or silence past <see cref="AtemSwitcherOptions.SilenceTimeout"/> moves the snapshot
/// to <see cref="SwitcherPhase.Unknown"/>; the last values survive only as
/// <see cref="SwitcherSnapshot.LastKnown"/>.
/// </summary>
public sealed class AtemSwitcher : ISwitcherState, IAsyncDisposable
{
    private const ushort MixEffectOne = 0;

    private readonly AtemSwitcherOptions _options;
    private readonly IAppLog _log;
    private readonly TimeProvider _timeProvider;
    private readonly SwitcherStateMachine _state;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lifecycle = new();

    private Task? _loop;
    private bool _started;
    private bool _stopped;
    private bool _disposed;
    private ushort _keepAliveId;

    public AtemSwitcher(
        AtemSwitcherOptions options,
        IAppLog log,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);
        options.Validate();

        _options = options;
        _log = log;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _state = new SwitcherStateMachine(options.SilenceTimeout, _timeProvider);
    }

    public SwitcherSnapshot Current => _state.Snapshot();

    public event EventHandler<SwitcherSnapshot>? Changed;

    /// <summary>Starts the background session loop. Calling it twice has no additional effect.</summary>
    public void Start()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_stopped)
            {
                throw new InvalidOperationException("A stopped ATEM client cannot be started again.");
            }

            if (_started)
            {
                return;
            }

            _started = true;
            _loop = Task.Run(() => RunAsync(_stop.Token));
        }
    }

    /// <summary>Stops the loop, closes the socket and logs the stop. Safe to call twice.</summary>
    public async Task StopAsync()
    {
        Task? loop;
        var started = false;

        lock (_lifecycle)
        {
            if (_stopped)
            {
                return;
            }

            _stopped = true;
            loop = _loop;
            started = _started;
            _stop.Cancel();
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _log.Error(
                    "switcher.error",
                    "the ATEM client stopped with an error",
                    ("exception", ex.GetType().Name),
                    ("reason", ex.Message));
            }
        }

        _state.Disconnected();
        PublishChanged();

        if (started)
        {
            _log.Information(
                "switcher.stopped",
                "ATEM client stopped and socket closed",
                ("host", _options.Host),
                ("port", _options.Port));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);

        lock (_lifecycle)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var reconnectDelay = _options.InitialReconnectDelay;

        while (!cancellationToken.IsCancellationRequested)
        {
            var outcome = await RunSessionAsync(cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            _state.Disconnected();
            PublishChanged();
            _log.Warning(
                "switcher.disconnected",
                "lost the ATEM session; switcher state is unknown",
                ("reason", outcome.Reason),
                ("host", _options.Host),
                ("port", _options.Port));

            if (outcome.HandshakeCompleted)
            {
                reconnectDelay = _options.InitialReconnectDelay;
            }

            var wait = reconnectDelay;
            if (!outcome.HandshakeCompleted)
            {
                reconnectDelay = Min(reconnectDelay * 2, _options.MaxReconnectDelay);
            }

            try
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<SessionOutcome> RunSessionAsync(CancellationToken cancellationToken)
    {
        var handshakeCompleted = false;

        try
        {
            _state.BeginConnection();
            _log.Debug(
                "switcher.connecting",
                "connecting to the ATEM",
                ("host", _options.Host),
                ("port", _options.Port));

            var address = ResolveAddress(_options.Host);
            using var socket = new UdpClient(address.AddressFamily);
            socket.Connect(address, _options.Port);

            await HandshakeAsync(socket, cancellationToken).ConfigureAwait(false);
            handshakeCompleted = true;
            await PumpAsync(socket, cancellationToken).ConfigureAwait(false);
            return new SessionOutcome(handshakeCompleted, "stopped");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new SessionOutcome(handshakeCompleted, "stopped");
        }
        catch (SocketException ex)
        {
            return new SessionOutcome(handshakeCompleted, ex.Message);
        }
        catch (AtemSessionException ex)
        {
            return new SessionOutcome(handshakeCompleted, ex.Message);
        }
        catch (ObjectDisposedException)
        {
            return new SessionOutcome(handshakeCompleted, "the socket was closed");
        }
        catch (Exception ex)
        {
            _log.Error(
                "switcher.error",
                "the ATEM session failed unexpectedly",
                ("exception", ex.GetType().Name),
                ("reason", ex.Message));
            return new SessionOutcome(handshakeCompleted, ex.Message);
        }
    }

    private async Task HandshakeAsync(UdpClient socket, CancellationToken cancellationToken)
    {
        var temporarySessionId = (ushort)Random.Shared.Next(1, 0x7FFF);
        Send(socket, AtemCodec.EncodeHandshake(temporarySessionId));

        var deadline = _timeProvider.GetUtcNow() + _options.ConnectTimeout;
        while (true)
        {
            var remaining = deadline - _timeProvider.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                throw new AtemSessionException("the switcher did not answer the handshake");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(remaining);

            UdpReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AtemSessionException("the switcher did not answer the handshake");
            }

            if (!AtemCodec.TryDecodePacket(result.Buffer, out var packet, out var error))
            {
                LogMalformed(result.Buffer.Length, error);
                continue;
            }

            if (!AtemCodec.TryReadHandshakeReply(packet!, out var status))
            {
                _log.Warning(
                    "switcher.malformed-packet",
                    "ignored a packet that was not a handshake reply during the handshake",
                    ("length", result.Buffer.Length));
                continue;
            }

            if (AtemCodec.IsRestartHandshake(status))
            {
                throw new AtemSessionException("the switcher asked the client to restart the handshake");
            }

            if (!AtemCodec.IsAcceptedHandshake(status))
            {
                throw new AtemSessionException($"the switcher rejected the handshake with status 0x{status:X2}");
            }

            var sessionId = packet!.Header.SessionId;
            Send(socket, AtemCodec.EncodeAck(sessionId, packet.Header.PacketId));
            _state.HandshakeAccepted();
            PublishChanged();
            _log.Information(
                "switcher.connected",
                "ATEM session established",
                ("host", _options.Host),
                ("port", _options.Port),
                ("handshake-session", sessionId));
            return;
        }
    }

    private async Task PumpAsync(UdpClient socket, CancellationToken cancellationToken)
    {
        var nextKeepAlive = _timeProvider.GetUtcNow() + _options.KeepAliveInterval;
        ushort? sessionId = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            if (_state.Snapshot().Connection != SwitcherConnection.Connected)
            {
                // A consumer can observe the silence timeout before this loop does; the
                // snapshot is the single place the timeout is applied.
                throw new AtemSessionException(
                    $"no valid packet from the switcher for {_options.SilenceTimeout}");
            }

            var now = _timeProvider.GetUtcNow();
            if (sessionId is { } establishedSession && now >= nextKeepAlive)
            {
                Send(socket, AtemCodec.EncodeKeepAlive(establishedSession, NextKeepAliveId()));
                nextKeepAlive = now + _options.KeepAliveInterval;
            }

            var wait = Min(
                nextKeepAlive - _timeProvider.GetUtcNow(),
                _options.SilenceTimeout);
            if (wait <= TimeSpan.Zero)
            {
                wait = TimeSpan.FromMilliseconds(1);
            }

            using var tick = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            tick.CancelAfter(wait);

            UdpReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(tick.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }

            HandleDatagram(socket, ref sessionId, result.Buffer);
        }
    }

    private void HandleDatagram(UdpClient socket, ref ushort? sessionId, byte[] datagram)
    {
        if (!AtemCodec.TryDecodePacket(datagram, out var packet, out var error))
        {
            LogMalformed(datagram.Length, error);
            return;
        }

        var decoded = packet!;

        if (sessionId is { } established && decoded.Header.SessionId != established)
        {
            _log.Debug(
                "switcher.foreign-session",
                "ignored a packet from another ATEM session",
                ("expected", established),
                ("received", decoded.Header.SessionId));
            return;
        }

        if (decoded.Header.Flags.HasFlag(AtemPacketFlags.NewSessionId))
        {
            _log.Warning(
                "switcher.malformed-packet",
                "ignored an unexpected handshake reply after the session was established");
            return;
        }

        if (decoded.Header.Flags.HasFlag(AtemPacketFlags.AckRequest))
        {
            Send(
                socket,
                AtemCodec.EncodeAck(
                    decoded.Header.SessionId,
                    decoded.Header.PacketId,
                    endOfInitialDump: decoded.Payload.Length == 0));
        }

        if (!CommandsAreWellFormed(decoded))
        {
            _log.Warning(
                "switcher.malformed-packet",
                "ignored a packet with a truncated switcher-state command",
                ("length", datagram.Length));
            return;
        }

        if (sessionId is null && decoded.Payload.Length > 0)
        {
            // The handshake reply may echo the temporary id; the switcher's assigned id
            // appears on the first state packet.
            sessionId = decoded.Header.SessionId;
            _log.Debug(
                "switcher.session-adopted",
                "adopted the session id from the first state packet",
                ("session", sessionId));
        }

        _state.ObservePacket();

        foreach (var command in decoded.Commands)
        {
            if (AtemCodec.TryReadProgramInput(command, out var programMe, out var programSource))
            {
                if (programMe == MixEffectOne)
                {
                    _state.ProgramInput(programSource);
                }

                continue;
            }

            if (AtemCodec.TryReadPreviewInput(command, out var previewMe, out var previewSource))
            {
                if (previewMe == MixEffectOne)
                {
                    _state.PreviewInput(previewSource);
                }

                continue;
            }

            if (AtemCodec.TryReadTransitionPosition(command, out var transitionMe, out var inTransition))
            {
                if (transitionMe == MixEffectOne)
                {
                    _state.TransitionPosition(inTransition);
                }
            }
        }

        PublishChanged();
    }

    private void PublishChanged()
    {
        var handler = Changed;
        if (handler is null)
        {
            return;
        }

        var snapshot = Current;
        try
        {
            handler(this, snapshot);
        }
        catch (Exception exception)
        {
            _log.Warning(
                "switcher.changed-handler-failed",
                "a switcher state observer threw; the ATEM session continues",
                ("exception", exception.GetType().FullName),
                ("reason", exception.Message));
        }
    }

    private static bool CommandsAreWellFormed(AtemPacket packet)
    {
        foreach (var command in packet.Commands)
        {
            switch (command.Name)
            {
                case "PrgI":
                    if (!AtemCodec.TryReadProgramInput(command, out _, out _))
                    {
                        return false;
                    }

                    break;

                case "PrvI":
                    if (!AtemCodec.TryReadPreviewInput(command, out _, out _))
                    {
                        return false;
                    }

                    break;

                case "TrPs":
                    if (!AtemCodec.TryReadTransitionPosition(command, out _, out _))
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    private void LogMalformed(int length, string? reason) =>
        _log.Warning(
            "switcher.malformed-packet",
            "ignored a malformed ATEM packet",
            ("reason", reason),
            ("length", length));

    private static void Send(UdpClient socket, byte[] datagram) =>
        socket.Send(datagram, datagram.Length);

    private static IPAddress ResolveAddress(string host)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            return literal;
        }

        var addresses = Dns.GetHostAddresses(host);
        return addresses.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new SocketException((int)SocketError.HostNotFound);
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;

    private ushort NextKeepAliveId() =>
        ++_keepAliveId >= 0x7FFF ? _keepAliveId = 1 : _keepAliveId;

    private sealed record SessionOutcome(bool HandshakeCompleted, string Reason);

    private sealed class AtemSessionException(string reason) : Exception(reason);
}
