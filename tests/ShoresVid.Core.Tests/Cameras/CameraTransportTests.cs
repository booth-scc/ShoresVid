using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>
/// The transport's behaviour against a camera that never touches a wire. Every test names a rule
/// from ticket #12: pacing, the queue, retry, stop, polls and the offline state.
/// </summary>
public class CameraTransportTests
{
    [Fact]
    public async Task An_absolute_move_is_sent_sequenced_and_reported_completed()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(panCounts: 0x03E8, tiltCounts: 0x012C, panSpeed: 10, tiltSpeed: 10);

        Assert.True(result.Succeeded, result.ToString());

        var command = Assert.Single(camera.Commands);
        Assert.Equal(
            Hex("81 01 06 02 0A 0A 00 03 0E 08 00 01 02 0C FF"),
            command.Payload);
        Assert.Equal(0x03E8, camera.Pan);
        Assert.Equal(0x012C, camera.Tilt);
        Assert.Equal(CameraConnectionState.Online, transport.State);
    }

    [Fact]
    public async Task An_absolute_zoom_is_its_own_documented_command()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.ZoomToAsync(zoomCounts: 0x4000);

        Assert.True(result.Succeeded, result.ToString());
        var command = Assert.Single(camera.Commands);
        Assert.Equal(Hex("81 01 04 47 04 00 00 00 FF"), command.Payload);
        Assert.Equal(0x4000, camera.Zoom);
    }

    [Fact]
    public async Task Follow_steering_sends_the_documented_pan_tilt_velocity_and_absolute_zoom()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.FollowSteerAsync(
            panVelocity: 6,
            tiltVelocity: -3,
            zoomCounts: 0x0BB8);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, camera.Commands.Count);
        Assert.Equal(Hex("81 01 06 01 06 03 02 02 FF"), camera.Commands[0].Payload);
        Assert.Equal(Hex("81 01 04 47 00 0B 0B 08 FF"), camera.Commands[1].Payload);
    }

    [Fact]
    public async Task A_zero_follow_velocity_sends_the_explicit_stop_and_the_absolute_zoom()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.FollowSteerAsync(panVelocity: 0, tiltVelocity: 0, zoomCounts: 0x1000);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, camera.Commands.Count);
        Assert.Equal(Hex("81 01 06 01 03 03 03 03 FF"), camera.Commands[0].Payload);
        Assert.Equal(Hex("81 01 04 47 01 00 00 00 FF"), camera.Commands[1].Payload);
    }

    [Fact]
    public async Task A_newer_follow_steering_tick_supersedes_the_older_one_instead_of_queueing()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(120) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(500),
            CompletionTimeout = TimeSpan.FromMilliseconds(500),
            CommandPacing = TimeSpan.FromMilliseconds(1),
        });

        var first = transport.FollowSteerAsync(panVelocity: 1, tiltVelocity: 0, zoomCounts: 0x1000);
        await WaitUntilAsync(() => camera.Commands.Any(command =>
            command.Payload is [0x81, 0x01, 0x06, 0x01, 0x01, ..]));

        var second = transport.FollowSteerAsync(panVelocity: 2, tiltVelocity: 0, zoomCounts: 0x2000);

        var firstResult = await first;
        Assert.Equal(CameraMoveOutcome.Preempted, firstResult.Outcome);
        Assert.Contains("superseded", firstResult.Detail);

        var secondResult = await second;
        Assert.True(secondResult.Succeeded, secondResult.ToString());

        var velocities = camera.Commands
            .Where(command => command.Payload is [0x81, 0x01, 0x06, 0x01, ..])
            .Select(command => command.Payload[4])
            .ToArray();
        Assert.Equal([1, 2], velocities);

        var zooms = camera.Commands
            .Where(command => command.Payload is [0x81, 0x01, 0x04, 0x47, ..])
            .Select(command => (command.Payload[4] << 12) | (command.Payload[5] << 8) |
                               (command.Payload[6] << 4) | command.Payload[7])
            .ToArray();
        Assert.Equal([0x2000], zooms);
    }

    [Fact]
    public async Task A_stop_clears_pending_follow_steering_so_it_never_resurfaces()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(150) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(500),
            CompletionTimeout = TimeSpan.FromMilliseconds(500),
            CommandPacing = TimeSpan.FromMilliseconds(1),
        });

        var inFlight = transport.FollowSteerAsync(panVelocity: 1, tiltVelocity: 0, zoomCounts: 0x1000);
        await WaitUntilAsync(() => camera.Commands.Any(command =>
            command.Payload is [0x81, 0x01, 0x06, 0x01, 0x01, ..]));
        var pending = transport.FollowSteerAsync(panVelocity: 2, tiltVelocity: 0, zoomCounts: 0x2000);

        await transport.StopAsync();

        Assert.Equal(CameraMoveOutcome.Preempted, (await inFlight).Outcome);
        Assert.Equal(CameraMoveOutcome.Preempted, (await pending).Outcome);
        Assert.DoesNotContain(camera.Commands, command =>
            command.Payload is [0x81, 0x01, 0x06, 0x01, 0x02, ..]);
        Assert.Contains(camera.Commands, IsStop);
    }

    [Fact]
    public async Task Follow_steering_with_a_zoom_outside_the_documented_range_is_rejected_before_send()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            transport.FollowSteerAsync(panVelocity: 1, tiltVelocity: 0, zoomCounts: 0x4001));

        Assert.Empty(camera.Commands);
    }

    [Fact]
    public async Task Every_command_carries_a_distinct_sequence_number()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        await transport.MoveToAsync(1, 2);
        await transport.MoveToAsync(3, 4);

        var sequences = camera.Commands.Select(command => command.Sequence).ToArray();
        Assert.Equal(sequences.Length, sequences.Distinct().Count());
    }

    [Fact]
    public async Task Absolute_moves_are_paced_instead_of_streamed()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera, options: FastOptions() with
        {
            CommandPacing = TimeSpan.FromMilliseconds(150),
        });

        var first = transport.MoveToAsync(1, 1);
        var second = transport.MoveToAsync(2, 2);
        var results = await Task.WhenAll(first, second);

        Assert.All(results, result => Assert.True(result.Succeeded, result.ToString()));

        var moves = PanTiltMoves(camera);
        Assert.Equal(2, moves.Count);
        Assert.True(
            moves[1].At - moves[0].At >= TimeSpan.FromMilliseconds(120),
            $"moves were {moves[1].At - moves[0].At} apart, expected about 150 ms");
    }

    [Fact]
    public async Task A_second_move_waits_for_the_first_to_complete()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(120) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(200),
            CompletionTimeout = TimeSpan.FromMilliseconds(300),
            CommandPacing = TimeSpan.FromMilliseconds(1),
        });

        var first = transport.MoveToAsync(1, 1);
        var second = transport.MoveToAsync(2, 2);
        var results = await Task.WhenAll(first, second);

        Assert.All(results, result => Assert.True(result.Succeeded, result.ToString()));

        var moves = PanTiltMoves(camera);
        Assert.Equal(2, moves.Count);
        Assert.True(
            moves[1].At - moves[0].At >= TimeSpan.FromMilliseconds(100),
            $"the second command was sent {moves[1].At - moves[0].At} after the first, before it completed");
    }

    [Fact]
    public async Task A_third_move_is_refused_while_two_are_outstanding()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(500) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(600),
            CompletionTimeout = TimeSpan.FromMilliseconds(700),
            CommandPacing = TimeSpan.FromMilliseconds(400),
        });

        var first = transport.MoveToAsync(1, 1);
        var second = transport.MoveToAsync(2, 2);
        var third = await transport.MoveToAsync(3, 3);

        Assert.Equal(CameraMoveOutcome.QueueFull, third.Outcome);
        await WaitUntilAsync(() => PanTiltMoves(camera).Count == 1);

        await transport.StopAsync();
        Assert.Equal(CameraMoveOutcome.Preempted, (await first).Outcome);
        Assert.Equal(CameraMoveOutcome.Preempted, (await second).Outcome);
        Assert.Single(PanTiltMoves(camera));
    }

    [Fact]
    public async Task A_lost_command_is_retried_once_because_an_absolute_target_is_idempotent()
    {
        var camera = new FakeViscaCamera { DropNextCommands = 1 };
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(panCounts: 0x0100, tiltCounts: 0x0200);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, PanTiltMoves(camera).Count);
        Assert.Equal(0x0100, camera.Pan);
    }

    [Fact]
    public async Task A_lost_completion_is_retried_once_and_does_not_mean_the_move_failed()
    {
        var camera = new FakeViscaCamera { DropNextCompletions = 1 };
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(panCounts: 0x0100, tiltCounts: 0x0200);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, PanTiltMoves(camera).Count);
    }

    [Fact]
    public async Task A_silent_camera_times_out_after_exactly_one_retry()
    {
        var camera = new FakeViscaCamera { Silent = true };
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(1, 2);

        Assert.Equal(CameraMoveOutcome.TimedOut, result.Outcome);
        Assert.Equal(2, PanTiltMoves(camera).Count);
    }

    [Fact]
    public async Task Buffer_full_is_surfaced_and_never_retried()
    {
        var camera = new FakeViscaCamera { BufferFullNextCommand = true };
        var log = new RecordingLog();
        await using var transport = Create(camera, log);

        var result = await transport.MoveToAsync(1, 2);

        Assert.Equal(CameraMoveOutcome.BufferFull, result.Outcome);
        Assert.Single(PanTiltMoves(camera));
        Assert.True(log.Contains("camera.transport.move.buffer-full", LogLevel.Warning));
    }

    [Theory]
    [InlineData(0x02, CameraMoveOutcome.Rejected)]
    [InlineData(0x41, CameraMoveOutcome.Rejected)]
    [InlineData(0x04, CameraMoveOutcome.Rejected)]
    public async Task A_camera_error_is_surfaced_and_never_retried(byte code, CameraMoveOutcome expected)
    {
        var camera = new FakeViscaCamera { ErrorCodeNextCommand = code };
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(1, 2);

        Assert.Equal(expected, result.Outcome);
        Assert.Single(PanTiltMoves(camera));
    }

    [Fact]
    public async Task A_corrupt_reply_is_ignored_and_the_move_is_retried()
    {
        var camera = new FakeViscaCamera { CorruptNextReply = true };
        var log = new RecordingLog();
        await using var transport = Create(camera, log);

        var result = await transport.MoveToAsync(1, 2);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, PanTiltMoves(camera).Count);
        Assert.True(log.Contains("camera.transport.reply.malformed", LogLevel.Warning));
    }

    [Fact]
    public async Task A_reply_with_the_wrong_sequence_is_not_read_as_the_answer()
    {
        var camera = new FakeViscaCamera { MisSequenceNextReply = true };
        var log = new RecordingLog();
        await using var transport = Create(camera, log);

        var result = await transport.MoveToAsync(1, 2);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Equal(2, PanTiltMoves(camera).Count);
        Assert.True(log.Contains("camera.transport.reply.stale", LogLevel.Debug));
    }

    [Fact]
    public async Task A_move_that_completes_slowly_is_not_mistaken_for_a_timeout()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(120) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(100),
            CompletionTimeout = TimeSpan.FromMilliseconds(400),
        });

        var result = await transport.MoveToAsync(1, 2);

        Assert.True(result.Succeeded, result.ToString());
        Assert.Single(PanTiltMoves(camera));
    }

    [Fact(Timeout = 15000)]
    public async Task An_unanswered_heartbeat_inquiry_is_not_retried()
    {
        var camera = new FakeViscaCamera { IgnoreInquiries = true };
        await using var transport = Create(camera, options: FastOptions() with
        {
            PollInterval = TimeSpan.FromHours(1),
        });

        await WaitUntilAsync(() => camera.Inquiries.Count > 0);
        await Task.Delay(TimeSpan.FromMilliseconds(150));

        Assert.Single(camera.Inquiries);
        Assert.Null(transport.LastPosition);
    }

    [Fact]
    public async Task One_outstanding_inquiry_is_enforced_across_the_heartbeat_and_explicit_polls()
    {
        var camera = new FakeViscaCamera { ResponseDelay = TimeSpan.FromMilliseconds(60) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(200),
            PollInterval = TimeSpan.FromMilliseconds(5),
            CommandPacing = TimeSpan.FromMilliseconds(5),
        });

        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull(await transport.PollPositionAsync());
        }

        Assert.Equal(1, camera.MaxConcurrentInquiries);
    }

    [Fact(Timeout = 15000)]
    public async Task A_stop_is_sent_now_and_drops_every_queued_move()
    {
        var camera = new FakeViscaCamera { CompletionDelay = TimeSpan.FromMilliseconds(400) };
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(600),
            CompletionTimeout = TimeSpan.FromMilliseconds(800),
            CommandPacing = TimeSpan.FromMilliseconds(300),
        });

        var inFlight = transport.MoveToAsync(1, 1);
        var queued = transport.MoveToAsync(2, 2);

        await WaitUntilAsync(() => PanTiltMoves(camera).Count == 1);
        await transport.StopAsync();

        Assert.Equal(CameraMoveOutcome.Preempted, (await inFlight).Outcome);
        Assert.Equal(CameraMoveOutcome.Preempted, (await queued).Outcome);
        Assert.Single(PanTiltMoves(camera));
        Assert.Contains(camera.Commands, command => command.Payload is [0x81, 0x01, 0x06, 0x01, 0x03, 0x03, 0x03, 0x03, 0xFF]);
    }

    [Fact(Timeout = 15000)]
    public async Task Repeating_a_stop_is_safe_and_still_sends_the_stop()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        await transport.StopAsync();
        await transport.StopAsync();

        Assert.Equal(2, camera.Commands.Count(command => IsStop(command)));
    }

    [Fact(Timeout = 15000)]
    public async Task A_stop_is_sent_even_when_the_camera_is_already_offline()
    {
        var camera = new FakeViscaCamera { Silent = true };
        await using var transport = Create(camera, options: FastOptions() with
        {
            OfflineAfterConsecutiveFailures = 1,
            PollInterval = TimeSpan.FromMilliseconds(20),
        });

        await WaitUntilAsync(() => transport.State == CameraConnectionState.Offline);
        await transport.StopAsync();

        Assert.Contains(camera.Commands, IsStop);
    }

    [Fact(Timeout = 15000)]
    public async Task Dispose_sends_the_stop_best_effort_and_logs_the_outcome()
    {
        var camera = new FakeViscaCamera();
        var log = new RecordingLog();
        var transport = Create(camera, log);

        await transport.PollPositionAsync();
        await transport.DisposeAsync();

        Assert.Contains(camera.Commands, IsStop);
        Assert.True(log.Contains("camera.transport.stop.sent", LogLevel.Information));
        Assert.True(log.Contains("camera.transport.disposed", LogLevel.Information));
    }

    [Fact(Timeout = 15000)]
    public async Task Dispose_abandons_queued_moves_and_logs_a_stop_that_never_answers()
    {
        var camera = new FakeViscaCamera { Silent = true, CompletionDelay = TimeSpan.FromMilliseconds(500) };
        var log = new RecordingLog();
        var transport = Create(camera, log, FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(600),
            CompletionTimeout = TimeSpan.FromMilliseconds(700),
            CommandPacing = TimeSpan.FromMilliseconds(300),
            ShutdownStopBudget = TimeSpan.FromMilliseconds(100),
        });

        var inFlight = transport.MoveToAsync(1, 1);
        var queued = transport.MoveToAsync(2, 2);

        await WaitUntilAsync(() => PanTiltMoves(camera).Count == 1);
        await transport.DisposeAsync();

        Assert.Equal(CameraMoveOutcome.Shutdown, (await inFlight).Outcome);
        Assert.Equal(CameraMoveOutcome.Shutdown, (await queued).Outcome);
        Assert.True(log.Contains("camera.transport.stop.failed", LogLevel.Warning));
    }

    [Fact(Timeout = 15000)]
    public async Task A_poll_returns_the_cameras_position_and_publishes_it()
    {
        var camera = new FakeViscaCamera { Pan = 0x1234, Tilt = 0x2345, Zoom = 0x0ABC };
        await using var transport = Create(camera);

        var position = await transport.PollPositionAsync();

        Assert.Equal(new CameraPosition(0x1234, 0x2345, 0x0ABC), position);
        Assert.Equal(position, transport.LastPosition);
    }

    [Fact(Timeout = 20000)]
    public async Task Polling_never_exceeds_the_configured_interval()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera, options: FastOptions() with
        {
            PollInterval = TimeSpan.FromMilliseconds(150),
        });

        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull(await transport.PollPositionAsync());
        }

        var polls = camera.Inquiries
            .Where(inquiry => inquiry.Payload is [0x81, 0x09, 0x06, 0x12, 0xFF])
            .Select(inquiry => inquiry.At)
            .ToArray();

        Assert.True(polls.Length >= 3, $"expected at least 3 polls, saw {polls.Length}");
        for (var i = 1; i < polls.Length; i++)
        {
            Assert.True(
                polls[i] - polls[i - 1] >= TimeSpan.FromMilliseconds(120),
                $"polls {i - 1} and {i} were {polls[i] - polls[i - 1]} apart, faster than the 150 ms cap");
        }
    }

    [Fact(Timeout = 15000)]
    public async Task Silence_makes_the_camera_offline_and_drops_the_stale_position()
    {
        var camera = new FakeViscaCamera();
        var states = new List<CameraConnectionState>();
        await using var transport = Create(camera, options: FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(40),
            OfflineAfterConsecutiveFailures = 2,
        });
        transport.StateChanged += (_, change) =>
        {
            lock (states)
            {
                states.Add(change.Current);
            }
        };

        await WaitUntilAsync(() => transport.LastPosition is not null);
        camera.Silent = true;

        await WaitUntilAsync(() => transport.State == CameraConnectionState.Offline);

        Assert.Null(transport.LastPosition);
        lock (states)
        {
            // The first Online transition may race the constructor, so only the offline edge is
            // asserted: that is the one this test forces.
            Assert.Contains(CameraConnectionState.Offline, states);
        }
    }

    [Fact(Timeout = 20000)]
    public async Task Going_offline_clears_the_queue_and_reconnecting_does_not_resume_it()
    {
        var camera = new FakeViscaCamera();
        var log = new RecordingLog();
        await using var transport = Create(camera, log, FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(60),
            CompletionTimeout = TimeSpan.FromMilliseconds(120),
            CommandPacing = TimeSpan.FromMilliseconds(300),
            PollInterval = TimeSpan.FromMilliseconds(20),
            OfflineAfterConsecutiveFailures = 3,
        });

        await WaitUntilAsync(() => transport.State == CameraConnectionState.Online);

        camera.Silent = true;
        var inFlight = transport.MoveToAsync(1, 1);
        var queued = transport.MoveToAsync(2, 2);

        await WaitUntilAsync(() => PanTiltMoves(camera).Count == 1);
        await WaitUntilAsync(() => transport.State == CameraConnectionState.Offline);

        var queuedResult = await queued;
        var inFlightResult = await inFlight;

        Assert.Equal(CameraMoveOutcome.Offline, queuedResult.Outcome);
        Assert.Equal(CameraMoveOutcome.TimedOut, inFlightResult.Outcome);
        Assert.True(log.Contains("camera.transport.queue.cleared", LogLevel.Warning));

        var commandsBeforeReconnect = PanTiltMoves(camera).Count;

        camera.Silent = false;
        await WaitUntilAsync(() => transport.State == CameraConnectionState.Online);

        Assert.Equal(commandsBeforeReconnect, PanTiltMoves(camera).Count);
    }

    [Fact(Timeout = 20000)]
    public async Task An_unreachable_socket_is_a_state_and_a_log_line_not_an_exception()
    {
        var camera = new FakeViscaCamera { AlwaysFailToOpen = true };
        var log = new RecordingLog();
        var transport = Create(camera, log, FastOptions() with
        {
            AckTimeout = TimeSpan.FromMilliseconds(30),
            PollInterval = TimeSpan.FromMilliseconds(20),
            ReconnectBackoffInitial = TimeSpan.FromMilliseconds(10),
            ReconnectBackoffMax = TimeSpan.FromMilliseconds(20),
            OfflineAfterConsecutiveFailures = 2,
        });

        try
        {
            var move = transport.MoveToAsync(1, 2);

            await WaitUntilAsync(() => transport.State == CameraConnectionState.Offline);

            Assert.Equal(CameraMoveOutcome.Offline, (await move).Outcome);
            Assert.Null(transport.LastPosition);
            Assert.True(log.Contains("camera.transport.failure", LogLevel.Warning));
            Assert.True(log.Contains("camera.transport.state", LogLevel.Information));

            await transport.DisposeAsync();

            Assert.True(log.Contains("camera.transport.stop.failed", LogLevel.Warning));
        }
        finally
        {
            await transport.DisposeAsync();
        }
    }

    [Fact(Timeout = 15000)]
    public async Task A_receive_error_reopens_the_link_and_the_heartbeat_recovers()
    {
        var camera = new FakeViscaCamera { ReceiveFailuresRemaining = 1 };
        var log = new RecordingLog();
        await using var transport = Create(camera, log, FastOptions() with
        {
            PollInterval = TimeSpan.FromMilliseconds(20),
        });

        // Online is raised by any successful conversation, so one poll can publish it on the
        // pan/tilt reply while the zoom reply is still outstanding. The position is the
        // heartbeat's actual evidence, so wait for it and only then require the online state.
        await WaitUntilAsync(() => transport.LastPosition is not null);

        Assert.Equal(CameraConnectionState.Online, transport.State);
        Assert.True(camera.OpenCalls >= 2, $"the link was opened {camera.OpenCalls} time(s)");
        Assert.True(log.Contains("camera.transport.receive-error", LogLevel.Warning));
    }

    [Fact(Timeout = 20000)]
    public async Task A_real_udp_loopback_camera_answers_a_move_and_a_poll()
    {
        await using var camera = new LoopbackViscaCamera();
        await using var transport = new ViscaCameraTransport(
            cameraId: "cam-loopback",
            link: new UdpViscaDatagramLink("127.0.0.1", camera.Port),
            log: new RecordingLog(),
            options: FastOptions() with
            {
                AckTimeout = TimeSpan.FromMilliseconds(500),
                CompletionTimeout = TimeSpan.FromMilliseconds(1000),
            });

        var move = await transport.MoveToAsync(panCounts: 0x03E8, tiltCounts: 0x012C);

        Assert.True(move.Succeeded, move.ToString());
        Assert.Equal(0x03E8, camera.Pan);
        Assert.Equal(0x012C, camera.Tilt);

        var position = await transport.PollPositionAsync();

        Assert.Equal(new CameraPosition(0x03E8, 0x012C, 0x1000), position);
    }

    private static bool IsStop(SentDatagram command) =>
        command.Payload is [0x81, 0x01, 0x06, 0x01, 0x03, 0x03, 0x03, 0x03, 0xFF];

    private static ViscaCameraOptions FastOptions() => new()
    {
        AckTimeout = TimeSpan.FromMilliseconds(60),
        CompletionTimeout = TimeSpan.FromMilliseconds(120),
        CommandPacing = TimeSpan.FromMilliseconds(10),
        PollInterval = TimeSpan.FromMilliseconds(20),
        ReconnectBackoffInitial = TimeSpan.FromMilliseconds(20),
        ReconnectBackoffMax = TimeSpan.FromMilliseconds(50),
    };

    private static ViscaCameraTransport Create(
        FakeViscaCamera camera,
        RecordingLog? log = null,
        ViscaCameraOptions? options = null) =>
        new(
            cameraId: "cam-1",
            link: camera,
            log: log ?? new RecordingLog(),
            options: options ?? FastOptions());

    private static IReadOnlyList<SentDatagram> PanTiltMoves(FakeViscaCamera camera) =>
        camera.Commands
            .Where(command => command.Payload is [0x81, 0x01, 0x06, 0x02, ..])
            .ToArray();

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException("The expected state was not reached.");
            }

            await Task.Delay(5);
        }
    }

    private static byte[] Hex(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Convert.ToByte(part, 16))
            .ToArray();
}
