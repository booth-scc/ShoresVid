using System.Threading.Channels;
using ShoresVid.Core.Cameras.Visca;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Cameras;

/// <summary>
/// A paced VISCA-over-IP transport for one Camera. It owns one UDP socket and at most one
/// command in flight, keeps at most <see cref="ViscaCameraOptions.MaxOutstandingMoves"/> moves
/// queued or in flight, correlates replies by sequence and reply type, and never retries a
/// relative move (it has no relative move to retry). A network failure is a state transition and
/// a log line; no method throws for one.
/// </summary>
internal sealed class ViscaCameraTransport : ICameraTransport
{
    private readonly string _cameraId;
    private readonly IViscaDatagramLink _link;
    private readonly IAppLog _log;
    private readonly ViscaCameraOptions _options;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _session;
    private readonly Lock _gate = new();
    private readonly Lock _replyGate = new();
    private readonly List<PendingMove> _queue = [];
    private readonly Dictionary<uint, Channel<byte[]>> _inboxes = [];
    private readonly SemaphoreSlim _moveSignal = new(0);
    private readonly SemaphoreSlim _pollGate = new(1, 1);

    private CameraConnectionState _state = CameraConnectionState.Connecting;
    private CameraPosition? _lastPosition;
    private PendingMove? _inFlight;
    private PendingSteer? _pendingSteer;
    private PendingSteer? _steeringInFlight;
    private uint _nextSequence = 1;
    private DateTimeOffset _lastCommandAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastPollAt = DateTimeOffset.MinValue;
    private int _consecutiveFailures;
    private int _disposed;

    public ViscaCameraTransport(string cameraId, string host, IAppLog log, ViscaCameraOptions? options = null)
        : this(cameraId, new UdpViscaDatagramLink(host), log, options, TimeProvider.System)
    {
    }

    public ViscaCameraTransport(
        string cameraId,
        IViscaDatagramLink link,
        IAppLog log,
        ViscaCameraOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);

        _cameraId = cameraId;
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _options = options ?? new ViscaCameraOptions();
        _options.Validate();
        _time = timeProvider ?? TimeProvider.System;

        _log.Information(
            "camera.transport.created",
            $"Camera {_cameraId} transport created; commands start at " +
            $"{Rate(_options.CommandPacing)}, polls at {Rate(_options.PollInterval)}.",
            ("camera", _cameraId),
            ("command-pacing-ms", _options.CommandPacing.TotalMilliseconds),
            ("poll-interval-ms", _options.PollInterval.TotalMilliseconds),
            ("ack-timeout-ms", _options.AckTimeout.TotalMilliseconds),
            ("completion-timeout-ms", _options.CompletionTimeout.TotalMilliseconds),
            ("max-outstanding-moves", _options.MaxOutstandingMoves));

        _session = Task.Run(() => RunAsync(_shutdown.Token));
    }

    public string CameraId => _cameraId;

    public CameraConnectionState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public CameraPosition? LastPosition
    {
        get
        {
            lock (_gate)
            {
                return _lastPosition;
            }
        }
    }

    public event EventHandler<CameraStateChangedEventArgs>? StateChanged;

    public Task<CameraMoveResult> MoveToAsync(
        ushort panCounts,
        ushort tiltCounts,
        byte panSpeed = 10,
        byte tiltSpeed = 10,
        CancellationToken cancellationToken = default) =>
        OfferMove(
            ViscaCommands.PanTiltAbsolute(panCounts, tiltCounts, panSpeed, tiltSpeed),
            "absolute pan/tilt move",
            cancellationToken);

    public Task<CameraMoveResult> ZoomToAsync(ushort zoomCounts, CancellationToken cancellationToken = default) =>
        OfferMove(ViscaCommands.ZoomAbsolute(zoomCounts), "absolute zoom move", cancellationToken);

    public Task<CameraMoveResult> FollowSteerAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        OfferFollowSteer(panVelocity, tiltVelocity, zoomCounts, cancellationToken);

    public Task<CameraMoveResult> SteerFollowAsync(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken = default) =>
        OfferFollowSteer(panVelocity, tiltVelocity, zoomCounts, cancellationToken);

    public async Task<CameraPosition?> PollPositionAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        return await PollCoreAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CameraMoveResult> StopAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport was disposed before the stop was sent");
        }

        List<PendingMove> dropped;
        PendingMove? inFlight;
        PendingSteer? pendingSteer;
        PendingSteer? steeringInFlight;
        lock (_gate)
        {
            dropped = [.. _queue];
            _queue.Clear();
            inFlight = _inFlight;
            pendingSteer = _pendingSteer;
            _pendingSteer = null;
            steeringInFlight = _steeringInFlight;
        }

        foreach (var move in dropped)
        {
            Complete(move, new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a stop preempted the move before it was sent"));
        }

        if (inFlight is not null)
        {
            inFlight.Completion.TrySetResult(new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a stop preempted the move in flight"));
        }

        if (pendingSteer is not null)
        {
            CompleteSteer(pendingSteer, new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a stop preempted the Follow steering before it was sent"));
        }

        if (steeringInFlight is not null)
        {
            CompleteSteer(steeringInFlight, new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a stop preempted the Follow steering in flight"));
        }

        if (dropped.Count > 0 || inFlight is not null || pendingSteer is not null || steeringInFlight is not null)
        {
            _log.Information(
                "camera.transport.stop.preempted",
                $"Camera {_cameraId} stop dropped {dropped.Count} queued move(s) and abandoned the move in flight.",
                ("camera", _cameraId),
                ("queued", dropped.Count),
                ("in-flight", inFlight is not null));
        }

        return await SendStopBestEffortAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        List<PendingMove> queued;
        PendingMove? inFlight;
        PendingSteer? pendingSteer;
        PendingSteer? steeringInFlight;
        lock (_gate)
        {
            queued = [.. _queue];
            _queue.Clear();
            inFlight = _inFlight;
            pendingSteer = _pendingSteer;
            _pendingSteer = null;
            steeringInFlight = _steeringInFlight;
        }

        foreach (var move in queued)
        {
            Complete(move, new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport was disposed before the move was sent"));
        }

        if (inFlight is not null)
        {
            inFlight.Completion.TrySetResult(new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport was disposed during the move"));
        }

        if (pendingSteer is not null)
        {
            CompleteSteer(pendingSteer, new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport was disposed before the Follow steering was sent"));
        }

        if (steeringInFlight is not null)
        {
            CompleteSteer(steeringInFlight, new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport was disposed during Follow steering"));
        }

        using var stopBudget = new CancellationTokenSource(_options.ShutdownStopBudget);
        try
        {
            await SendStopBestEffortAsync(stopBudget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Warning(
                "camera.transport.stop.failed",
                $"The stop sent while disposing camera {_cameraId} was not confirmed within " +
                $"{_options.ShutdownStopBudget.TotalMilliseconds:0} ms.",
                ("camera", _cameraId));
        }
        catch (Exception exception)
        {
            _log.Warning(
                "camera.transport.stop.failed",
                $"The stop sent while disposing camera {_cameraId} failed: {exception.Message}",
                ("camera", _cameraId));
        }

        _shutdown.Cancel();
        try
        {
            await _session.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Warning(
                "camera.transport.session-ended",
                $"The camera transport for {_cameraId} ended with {exception.GetType().Name}.",
                ("camera", _cameraId));
        }

        _link.Dispose();
        _log.Information(
            "camera.transport.disposed",
            $"Camera {_cameraId} transport disposed.",
            ("camera", _cameraId));

        StateChanged = null;
        _shutdown.Dispose();
        // The semaphores are deliberately not disposed: a caller may still be inside a poll that
        // raced disposal, and SemaphoreSlim holds no OS handle unless its WaitHandle is asked for.
    }

    private Task<CameraMoveResult> OfferMove(byte[] payload, string what, CancellationToken cancellationToken)
    {
        var move = new PendingMove(payload, what);

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return Task.FromResult(new CameraMoveResult(
                    CameraMoveOutcome.Shutdown,
                    "the transport was disposed"));
            }

            if (_state == CameraConnectionState.Offline)
            {
                return Task.FromResult(new CameraMoveResult(
                    CameraMoveOutcome.Offline,
                    "the camera is offline; the move was not queued"));
            }

            var outstanding = _queue.Count + (_inFlight is null ? 0 : 1);
            if (outstanding >= _options.MaxOutstandingMoves)
            {
                _log.Warning(
                    "camera.transport.queue-full",
                    $"Camera {_cameraId} refused a {what}: {outstanding} move(s) are already outstanding.",
                    ("camera", _cameraId),
                    ("outstanding", outstanding),
                    ("max-outstanding", _options.MaxOutstandingMoves));
                return Task.FromResult(new CameraMoveResult(
                    CameraMoveOutcome.QueueFull,
                    $"camera {_cameraId} already has {outstanding} move(s) outstanding"));
            }

            _queue.Add(move);
        }

        move.Registration = cancellationToken.Register(() => CancelQueued(move));
        _moveSignal.Release();
        return move.Completion.Task;
    }

    private void CancelQueued(PendingMove move)
    {
        lock (_gate)
        {
            if (!_queue.Remove(move))
            {
                // Already in flight: a dispatched absolute move is allowed to finish and report
                // its own outcome. Cancelling here would leave the camera moving with no report.
                return;
            }
        }

        Complete(move, new CameraMoveResult(
            CameraMoveOutcome.Cancelled,
            "the caller cancelled the move before it was sent"));
        _log.Information(
            "camera.transport.move.cancelled",
            $"Camera {_cameraId} cancelled a queued {move.What}.",
            ("camera", _cameraId));
    }

    private Task<CameraMoveResult> OfferFollowSteer(
        int panVelocity,
        int tiltVelocity,
        int zoomCounts,
        CancellationToken cancellationToken)
    {
        if (zoomCounts is < 0 or > ViscaCommands.ZoomPositionMax)
        {
            throw new ArgumentOutOfRangeException(
                nameof(zoomCounts),
                zoomCounts,
                $"Follow steering zoom must be 0-0x{ViscaCommands.ZoomPositionMax:X4}; the raw position field is not trusted.");
        }

        var steer = new PendingSteer(panVelocity, tiltVelocity, zoomCounts);

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return Task.FromResult(new CameraMoveResult(
                    CameraMoveOutcome.Shutdown,
                    "the transport was disposed"));
            }

            if (_state == CameraConnectionState.Offline)
            {
                return Task.FromResult(new CameraMoveResult(
                    CameraMoveOutcome.Offline,
                    "the camera is offline; the Follow steering was not sent"));
            }

            // Only the latest tick matters: a newer tick supersedes the older pending one rather
            // than growing a queue, and any older in-flight tick reports Preempted.
            if (_pendingSteer is not null)
            {
                CompleteSteer(_pendingSteer, new CameraMoveResult(
                    CameraMoveOutcome.Preempted,
                    "a newer Follow steering tick superseded this one before it was sent"));
            }

            if (_steeringInFlight is not null)
            {
                CompleteSteer(_steeringInFlight, new CameraMoveResult(
                    CameraMoveOutcome.Preempted,
                    "a newer Follow steering tick superseded this one"));
            }

            _pendingSteer = steer;
        }

        steer.Registration = cancellationToken.Register(() => CancelPendingSteer(steer));
        _moveSignal.Release();
        return steer.Completion.Task;
    }

    private void CancelPendingSteer(PendingSteer steer)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_pendingSteer, steer))
            {
                return;
            }

            _pendingSteer = null;
        }

        CompleteSteer(steer, new CameraMoveResult(
            CameraMoveOutcome.Cancelled,
            "the caller cancelled the Follow steering before it was sent"));
        _log.Information(
            "camera.transport.follow-steer.cancelled",
            $"Camera {_cameraId} cancelled a queued Follow steering tick.",
            ("camera", _cameraId));
    }

    private static void Complete(PendingMove move, CameraMoveResult result)
    {
        move.Completion.TrySetResult(result);
        move.Registration.Dispose();
    }

    private static void CompleteSteer(PendingSteer steer, CameraMoveResult result)
    {
        steer.Completion.TrySetResult(result);
        steer.Registration.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await OpenWithRetryAsync(cancellationToken).ConfigureAwait(false);

            await Task.WhenAll(
                ReceiveLoopAsync(cancellationToken),
                DispatchLoopAsync(cancellationToken),
                PollLoopAsync(cancellationToken)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Disposal is the normal end of the session.
        }
        catch (Exception exception)
        {
            _log.Error(
                "camera.transport.session-ended",
                $"The camera transport for {_cameraId} stopped unexpectedly: {exception.Message}",
                ("camera", _cameraId),
                ("exception", exception.GetType().FullName));
            SetState(CameraConnectionState.Offline, "the transport session failed");
        }
    }

    private async Task OpenWithRetryAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _link.OpenAsync(cancellationToken).ConfigureAwait(false);
                _log.Information(
                    "camera.transport.opened",
                    $"Camera {_cameraId} UDP socket opened.",
                    ("camera", _cameraId));
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                RecordFailure($"opening the UDP socket failed: {exception.Message}");
                await DelayAsync(CurrentBackoff(), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            byte[] datagram;
            try
            {
                datagram = await _link.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _log.Warning(
                    "camera.transport.receive-error",
                    $"Camera {_cameraId} could not receive a datagram: {exception.Message}. Reopening the link.",
                    ("camera", _cameraId));
                _link.Close();
                await OpenWithRetryAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            HandleDatagram(datagram);
        }
    }

    private void HandleDatagram(byte[] datagram)
    {
        if (!ViscaDatagram.TryReadHeader(datagram, out var type, out _, out var sequence) ||
            type != ViscaPacketType.Reply)
        {
            _log.Debug(
                "camera.transport.reply.ignored",
                $"Camera {_cameraId} dropped a datagram that is not a VISCA reply.",
                ("camera", _cameraId),
                ("bytes", ViscaDatagram.Hex(datagram)));
            return;
        }

        Channel<byte[]>? inbox;
        lock (_replyGate)
        {
            _inboxes.TryGetValue(sequence, out inbox);
        }

        if (inbox is null)
        {
            _log.Debug(
                "camera.transport.reply.stale",
                $"Camera {_cameraId} dropped a reply with sequence {sequence}: nothing is waiting for it.",
                ("camera", _cameraId),
                ("sequence", sequence),
                ("bytes", ViscaDatagram.Hex(datagram)));
            return;
        }

        inbox.Writer.TryWrite(datagram);
    }

    private async Task DispatchLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await _moveSignal.WaitAsync(cancellationToken).ConfigureAwait(false);

            while (true)
            {
                PendingMove? move = null;
                PendingSteer? steer = null;
                lock (_gate)
                {
                    if (_pendingSteer is not null)
                    {
                        steer = _pendingSteer;
                        _pendingSteer = null;
                        _steeringInFlight = steer;
                    }
                    else if (_queue.Count > 0)
                    {
                        move = _queue[0];
                        _queue.RemoveAt(0);
                        _inFlight = move;
                    }
                    else
                    {
                        break;
                    }
                }

                CameraMoveResult result;
                if (steer is not null)
                {
                    try
                    {
                        result = await SendSteerAsync(steer, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        result = new CameraMoveResult(
                            CameraMoveOutcome.Shutdown,
                            "the transport shut down during Follow steering");
                    }

                    lock (_gate)
                    {
                        if (ReferenceEquals(_steeringInFlight, steer))
                        {
                            _steeringInFlight = null;
                        }
                    }

                    CompleteSteer(steer, result);
                    continue;
                }

                try
                {
                    result = await SendMoveAsync(move!, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    result = new CameraMoveResult(
                        CameraMoveOutcome.Shutdown,
                        "the transport shut down during the move");
                }

                lock (_gate)
                {
                    if (ReferenceEquals(_inFlight, move))
                    {
                        _inFlight = null;
                    }
                }

                Complete(move!, result);
            }
        }
    }

    private async Task<CameraMoveResult> SendSteerAsync(
        PendingSteer steer,
        CancellationToken cancellationToken)
    {
        if (steer.Completion.Task.IsCompleted)
        {
            return new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a newer Follow steering tick superseded this one before it was sent");
        }

        var panTilt = await ConverseAsync(
            ViscaCommands.PanTiltVelocity(steer.PanVelocity, steer.TiltVelocity),
            ViscaPacketType.Command,
            expectPosition: false,
            cancellationToken).ConfigureAwait(false);

        var panTiltResult = MapSteerConversation(panTilt, "pan/tilt velocity");
        if (!panTiltResult.Succeeded)
        {
            return panTiltResult;
        }

        if (steer.Completion.Task.IsCompleted)
        {
            return new CameraMoveResult(
                CameraMoveOutcome.Preempted,
                "a newer Follow steering tick superseded this one");
        }

        var zoom = await ConverseAsync(
            ViscaCommands.ZoomAbsolute((ushort)steer.ZoomCounts),
            ViscaPacketType.Command,
            expectPosition: false,
            cancellationToken).ConfigureAwait(false);

        return MapSteerConversation(zoom, "absolute zoom");
    }

    private CameraMoveResult MapSteerConversation(ConversationResult conversation, string what) =>
        conversation.Status switch
        {
            ConversationStatus.Completed => new CameraMoveResult(
                CameraMoveOutcome.Completed,
                $"camera {_cameraId} completed the Follow {what}"),
            ConversationStatus.CameraError when conversation.Error?.Code == 0x03 =>
                new CameraMoveResult(CameraMoveOutcome.BufferFull, conversation.Error!.Description),
            ConversationStatus.CameraError =>
                new CameraMoveResult(CameraMoveOutcome.Rejected, conversation.Error!.Description),
            ConversationStatus.Cancelled => new CameraMoveResult(
                CameraMoveOutcome.Shutdown,
                "the transport shut down during Follow steering"),
            ConversationStatus.SendFailed => new CameraMoveResult(
                CameraMoveOutcome.Failed,
                conversation.Detail),
            _ => new CameraMoveResult(CameraMoveOutcome.TimedOut, conversation.Detail),
        };

    private async Task<CameraMoveResult> SendMoveAsync(PendingMove move, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= _options.MaxAttemptsPerMove; attempt++)
        {
            if (move.Completion.Task.IsCompleted)
            {
                return new CameraMoveResult(
                    CameraMoveOutcome.Preempted,
                    "a stop abandoned the move before it was sent");
            }

            await WaitForPacingAsync(cancellationToken).ConfigureAwait(false);

            if (move.Completion.Task.IsCompleted)
            {
                return new CameraMoveResult(
                    CameraMoveOutcome.Preempted,
                    "a stop abandoned the move before it was sent");
            }

            var conversation = await ConverseAsync(
                move.Payload,
                ViscaPacketType.Command,
                expectPosition: false,
                cancellationToken).ConfigureAwait(false);

            switch (conversation.Status)
            {
                case ConversationStatus.Completed:
                    _log.Debug(
                        "camera.transport.move.completed",
                        $"Camera {_cameraId} completed a {move.What}.",
                        ("camera", _cameraId),
                        ("what", move.What));
                    return new CameraMoveResult(
                        CameraMoveOutcome.Completed,
                        $"camera {_cameraId} completed the {move.What}");

                case ConversationStatus.CameraError:
                    var error = conversation.Error!;
                    _log.Warning(
                        error.Code == 0x03 ? "camera.transport.move.buffer-full" : "camera.transport.move.rejected",
                        $"Camera {_cameraId} refused a {move.What}: {error.Description}.",
                        ("camera", _cameraId),
                        ("what", move.What),
                        ("socket", error.Socket),
                        ("code", $"0x{error.Code:X2}"));
                    return new CameraMoveResult(
                        error.Code == 0x03 ? CameraMoveOutcome.BufferFull : CameraMoveOutcome.Rejected,
                        error.Description);

                case ConversationStatus.Cancelled:
                    return new CameraMoveResult(
                        CameraMoveOutcome.Shutdown,
                        "the transport shut down during the move");

                case ConversationStatus.SendFailed:
                    if (attempt < _options.MaxAttemptsPerMove)
                    {
                        Retry(move, attempt, conversation.Detail);
                        continue;
                    }

                    return new CameraMoveResult(CameraMoveOutcome.Failed, conversation.Detail);

                case ConversationStatus.Timeout:
                    if (attempt < _options.MaxAttemptsPerMove)
                    {
                        Retry(move, attempt, conversation.Detail);
                        continue;
                    }

                    return new CameraMoveResult(CameraMoveOutcome.TimedOut, conversation.Detail);
            }
        }

        return new CameraMoveResult(CameraMoveOutcome.TimedOut, "the move exhausted its attempts");
    }

    private void Retry(PendingMove move, int attempt, string detail)
    {
        _log.Warning(
            "camera.transport.move.retry",
            $"Camera {_cameraId} retrying the {move.What} once (attempt {attempt + 1} of " +
            $"{_options.MaxAttemptsPerMove}); the absolute target makes the retry idempotent.",
            ("camera", _cameraId),
            ("what", move.What),
            ("attempt", attempt + 1),
            ("reason", detail));
    }

    private async Task<ConversationResult> ConverseAsync(
        byte[] payload,
        ViscaPacketType packetType,
        bool expectPosition,
        CancellationToken cancellationToken)
    {
        var sequence = NextSequence();
        var inbox = Channel.CreateUnbounded<byte[]>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        lock (_replyGate)
        {
            _inboxes[sequence] = inbox;
        }

        try
        {
            var datagram = ViscaDatagram.Frame(packetType, payload, sequence);

            try
            {
                await _link.SendAsync(datagram, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new ConversationResult(ConversationStatus.Cancelled, Detail: "the transport shut down");
            }
            catch (Exception exception)
            {
                RecordFailure($"sending to the camera failed: {exception.Message}");
                return new ConversationResult(ConversationStatus.SendFailed, Detail: exception.Message);
            }

            _log.Debug(
                "camera.transport.sent",
                $"Camera {_cameraId} sent sequence {sequence}.",
                ("camera", _cameraId),
                ("sequence", sequence),
                ("packet-type", packetType.ToString()),
                ("bytes", ViscaDatagram.Hex(datagram)),
                ("reply-expected", expectPosition ? "position" : "ack+completion"));

            var deadline = _time.GetUtcNow() + _options.AckTimeout;

            while (true)
            {
                var replyDatagram = await ReadReplyAsync(inbox.Reader, deadline, cancellationToken)
                    .ConfigureAwait(false);

                if (replyDatagram is null)
                {
                    RecordFailure(
                        $"no {(expectPosition ? "inquiry reply" : "reply")} to sequence {sequence} within " +
                        $"{_options.AckTimeout.TotalMilliseconds:0} ms");
                    return new ConversationResult(
                        ConversationStatus.Timeout,
                        Detail: $"no reply to sequence {sequence}");
                }

                switch (ViscaReplyParser.Parse(replyDatagram, sequence))
                {
                    case ViscaReply.Malformed malformed:
                        _log.Warning(
                            "camera.transport.reply.malformed",
                            $"Camera {_cameraId} sent an unusable reply to sequence {sequence}: {malformed.Reason}",
                            ("camera", _cameraId),
                            ("sequence", sequence),
                            ("bytes", ViscaDatagram.Hex(replyDatagram)));
                        continue;

                    case ViscaReply.Stale stale:
                        _log.Debug(
                            "camera.transport.reply.stale",
                            $"Camera {_cameraId} sent sequence {stale.Sequence} while {sequence} was outstanding.",
                            ("camera", _cameraId),
                            ("expected", sequence),
                            ("actual", stale.Sequence));
                        continue;

                    case ViscaReply.Error error:
                        RecordSuccess();
                        return new ConversationResult(
                            ConversationStatus.CameraError,
                            Error: error,
                            Detail: error.Description);

                    case ViscaReply.Ack:
                        if (expectPosition)
                        {
                            continue;
                        }

                        RecordSuccess();
                        deadline = _time.GetUtcNow() + _options.CompletionTimeout;
                        continue;

                    case ViscaReply.Completion:
                        if (expectPosition)
                        {
                            continue;
                        }

                        RecordSuccess();
                        return new ConversationResult(ConversationStatus.Completed);

                    case ViscaReply.PanTilt panTilt when expectPosition:
                        RecordSuccess();
                        return new ConversationResult(
                            ConversationStatus.Completed,
                            Reply: panTilt);

                    case ViscaReply.Zoom zoom when expectPosition:
                        RecordSuccess();
                        return new ConversationResult(
                            ConversationStatus.Completed,
                            Reply: zoom);

                    default:
                        _log.Debug(
                            "camera.transport.reply.unexpected",
                            $"Camera {_cameraId} sent a reply to sequence {sequence} that does not answer this packet.",
                            ("camera", _cameraId),
                            ("sequence", sequence),
                            ("bytes", ViscaDatagram.Hex(replyDatagram)));
                        continue;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new ConversationResult(ConversationStatus.Cancelled, Detail: "the transport shut down");
        }
        finally
        {
            lock (_replyGate)
            {
                _inboxes.Remove(sequence);
            }
        }
    }

    private async Task<byte[]?> ReadReplyAsync(
        ChannelReader<byte[]> reader,
        DateTimeOffset deadline,
        CancellationToken cancellationToken)
    {
        var remaining = deadline - _time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return null;
        }

        try
        {
            return await reader.ReadAsync(cancellationToken)
                .AsTask()
                .WaitAsync(remaining, _time, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // PollCore is designed not to throw for network trouble; this guards a bug from
                // turning the heartbeat into a dead task.
                _log.Warning(
                    "camera.transport.poll.error",
                    $"Camera {_cameraId} position poll failed unexpectedly: {exception.Message}",
                    ("camera", _cameraId));
            }

            var wait = State == CameraConnectionState.Offline
                ? CurrentBackoff()
                : _options.PollInterval;

            try
            {
                await DelayAsync(wait, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<CameraPosition?> PollCoreAsync(CancellationToken cancellationToken)
    {
        await _pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = _options.PollInterval - (_time.GetUtcNow() - _lastPollAt);
            if (wait > TimeSpan.Zero)
            {
                await DelayAsync(wait, cancellationToken).ConfigureAwait(false);
            }

            lock (_gate)
            {
                _lastPollAt = _time.GetUtcNow();
            }

            var panTilt = await ConverseAsync(
                ViscaCommands.PanTiltPositionInquiry(),
                ViscaPacketType.Inquiry,
                expectPosition: true,
                cancellationToken).ConfigureAwait(false);

            if (panTilt.Status != ConversationStatus.Completed || panTilt.Reply is not ViscaReply.PanTilt panTiltReply)
            {
                _log.Debug(
                    "camera.transport.poll.failed",
                    $"Camera {_cameraId} pan/tilt poll did not produce a position.",
                    ("camera", _cameraId),
                    ("status", panTilt.Status.ToString()));
                return null;
            }

            var zoom = await ConverseAsync(
                ViscaCommands.ZoomPositionInquiry(),
                ViscaPacketType.Inquiry,
                expectPosition: true,
                cancellationToken).ConfigureAwait(false);

            if (zoom.Status != ConversationStatus.Completed || zoom.Reply is not ViscaReply.Zoom zoomReply)
            {
                _log.Debug(
                    "camera.transport.poll.failed",
                    $"Camera {_cameraId} zoom poll did not produce a position.",
                    ("camera", _cameraId),
                    ("status", zoom.Status.ToString()));
                return null;
            }

            var position = new CameraPosition(
                panTiltReply.PanCounts,
                panTiltReply.TiltCounts,
                zoomReply.Position);

            lock (_gate)
            {
                _lastPosition = position;
            }

            _log.Debug(
                "camera.transport.position",
                $"Camera {_cameraId} position pan={position.PanCounts} tilt={position.TiltCounts} " +
                $"zoom={position.ZoomCounts}.",
                ("camera", _cameraId),
                ("pan", position.PanCounts),
                ("tilt", position.TiltCounts),
                ("zoom", position.ZoomCounts));

            return position;
        }
        finally
        {
            _pollGate.Release();
        }
    }

    private async Task<CameraMoveResult> SendStopBestEffortAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _lastCommandAt = _time.GetUtcNow();
        }

        var conversation = await ConverseAsync(
            ViscaCommands.PanTiltStop(),
            ViscaPacketType.Command,
            expectPosition: false,
            cancellationToken).ConfigureAwait(false);

        if (conversation.Status == ConversationStatus.Completed)
        {
            _log.Information(
                "camera.transport.stop.sent",
                $"Camera {_cameraId} stop was acknowledged and completed.",
                ("camera", _cameraId));
            return new CameraMoveResult(
                CameraMoveOutcome.Completed,
                $"camera {_cameraId} acknowledged the stop");
        }

        _log.Warning(
            "camera.transport.stop.failed",
            $"Camera {_cameraId} stop was not confirmed: {conversation.Status} {conversation.Detail}",
            ("camera", _cameraId),
            ("status", conversation.Status.ToString()));

        var outcome = conversation.Status switch
        {
            ConversationStatus.Timeout => CameraMoveOutcome.TimedOut,
            ConversationStatus.CameraError => CameraMoveOutcome.Rejected,
            ConversationStatus.Cancelled => CameraMoveOutcome.Shutdown,
            _ => CameraMoveOutcome.Failed,
        };

        return new CameraMoveResult(
            outcome,
            $"camera {_cameraId} did not confirm the stop: {conversation.Detail}");
    }

    private async Task WaitForPacingAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                wait = _options.CommandPacing - (_time.GetUtcNow() - _lastCommandAt);
                if (wait <= TimeSpan.Zero)
                {
                    _lastCommandAt = _time.GetUtcNow();
                    return;
                }
            }

            await DelayAsync(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, _time, cancellationToken);

    private uint NextSequence()
    {
        lock (_replyGate)
        {
            return _nextSequence++;
        }
    }

    private void RecordSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
        }

        SetState(CameraConnectionState.Online, "the camera answered");
    }

    private void RecordFailure(string what)
    {
        int failures;
        lock (_gate)
        {
            failures = ++_consecutiveFailures;
        }

        _log.Warning(
            "camera.transport.failure",
            $"Camera {_cameraId} conversation failed: {what}.",
            ("camera", _cameraId),
            ("consecutive-failures", failures),
            ("offline-after", _options.OfflineAfterConsecutiveFailures));

        if (failures >= _options.OfflineAfterConsecutiveFailures)
        {
            SetState(
                CameraConnectionState.Offline,
                $"{failures} consecutive conversations went unanswered");
        }
    }

    private void SetState(CameraConnectionState next, string reason)
    {
        CameraConnectionState previous;
        lock (_gate)
        {
            if (_state == next)
            {
                return;
            }

            previous = _state;
            _state = next;
        }

        _log.Information(
            "camera.transport.state",
            $"Camera {_cameraId} is {next}: {reason}.",
            ("camera", _cameraId),
            ("previous", previous.ToString()),
            ("current", next.ToString()));

        if (next == CameraConnectionState.Offline)
        {
            // A position read before the camera went silent is not a fact about now.
            lock (_gate)
            {
                _lastPosition = null;
            }

            AbandonQueuedMoves();
        }

        try
        {
            StateChanged?.Invoke(this, new CameraStateChangedEventArgs(previous, next));
        }
        catch (Exception exception)
        {
            _log.Error(
                "camera.transport.state-handler-failed",
                $"A camera state handler threw: {exception.Message}",
                ("camera", _cameraId));
        }
    }

    private void AbandonQueuedMoves()
    {
        List<PendingMove> dropped;
        PendingSteer? droppedSteer;
        lock (_gate)
        {
            dropped = [.. _queue];
            _queue.Clear();
            droppedSteer = _pendingSteer;
            _pendingSteer = null;
        }

        foreach (var move in dropped)
        {
            Complete(move, new CameraMoveResult(
                CameraMoveOutcome.Offline,
                "the camera went offline before the move was sent"));
        }

        if (droppedSteer is not null)
        {
            CompleteSteer(droppedSteer, new CameraMoveResult(
                CameraMoveOutcome.Offline,
                "the camera went offline before the Follow steering was sent"));
        }

        if (dropped.Count > 0 || droppedSteer is not null)
        {
            _log.Warning(
                "camera.transport.queue.cleared",
                $"Camera {_cameraId} went offline; {dropped.Count} queued move(s) were dropped " +
                "so nothing resumes on reconnect.",
                ("camera", _cameraId),
                ("dropped", dropped.Count));
        }
    }

    private TimeSpan CurrentBackoff()
    {
        int failures;
        lock (_gate)
        {
            failures = Math.Max(1, _consecutiveFailures);
        }

        var multiplier = Math.Pow(2, Math.Min(failures - 1, 8));
        var milliseconds = _options.ReconnectBackoffInitial.TotalMilliseconds * multiplier;
        return TimeSpan.FromMilliseconds(
            Math.Min(milliseconds, _options.ReconnectBackoffMax.TotalMilliseconds));
    }

    private static string Rate(TimeSpan interval) =>
        interval <= TimeSpan.Zero
            ? "unpaced"
            : $"{1000 / Math.Max(1, interval.TotalMilliseconds):0.#} Hz";

    private enum ConversationStatus
    {
        Completed,
        Timeout,
        CameraError,
        SendFailed,
        Cancelled,
    }

    private readonly record struct ConversationResult(
        ConversationStatus Status,
        ViscaReply.Error? Error = null,
        ViscaReply? Reply = null,
        string Detail = "");

    private sealed class PendingMove(byte[] payload, string what)
    {
        public byte[] Payload { get; } = payload;

        public string What { get; } = what;

        public TaskCompletionSource<CameraMoveResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }
    }

    private sealed class PendingSteer(int panVelocity, int tiltVelocity, int zoomCounts)
    {
        public int PanVelocity { get; } = panVelocity;

        public int TiltVelocity { get; } = tiltVelocity;

        public int ZoomCounts { get; } = zoomCounts;

        public TaskCompletionSource<CameraMoveResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }
    }
}
