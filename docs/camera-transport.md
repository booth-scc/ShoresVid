# Camera transport — VISCA over IP, paced and stoppable

Ticket: [#12](https://github.com/booth-scc/ShoresVid/issues/12). Code:
[`src/ShoresVid.Core/Cameras/`](../src/ShoresVid.Core/Cameras/). Wire facts:
[`docs/research/birddog-x4-visca.md`](research/birddog-x4-visca.md).

**No datagram in this repository has been sent to a camera.** The module is exercised offline
against fixed byte fixtures, an in-process fake camera and a UDP loopback camera. The inquiry
reply layout, the ACK/completion timings, the safe command rate and buffer-full behaviour are
**OUTSTANDING** in the same sense as the research note: a hypothesis is pinned by a test, not by
hardware.

## What exists

```csharp
internal interface ICameraTransport : IAsyncDisposable
{
    string CameraId { get; }
    CameraConnectionState State { get; }       // Connecting / Online / Offline
    CameraPosition? LastPosition { get; }
    event EventHandler<CameraStateChangedEventArgs>? StateChanged;

    Task<CameraMoveResult> MoveToAsync(ushort pan, ushort tilt, byte panSpeed = 10, byte tiltSpeed = 10, ...);
    Task<CameraMoveResult> ZoomToAsync(ushort zoom, ...);
    Task<CameraMoveResult> FollowSteerAsync(int panVelocity, int tiltVelocity, int zoomCounts, ...);
    Task<CameraMoveResult> StopAsync(...);   // says whether the camera acknowledged it
    Task<CameraPosition?> PollPositionAsync(...);
}
```

`FollowSteerAsync` is the internal Follow-steering operation: it sends the documented PTZ Direct
pan/tilt velocity command (`81 01 06 01 vv ww 0p 0q FF`, with the explicit `81 01 06 01 03 03 03 03 FF`
stop form when both axes are zero) followed by the absolute zoom command (`81 01 04 47 0p0q0r0s FF`).
Direct speed codes are 0–24 pan and 0–20 tilt (research §3, §9 item 2); signed velocities are clamped to
those maxima. It is the only steering operation on the transport. A newer steering tick supersedes
the older pending tick instead of queueing, an explicit stop drops pending steering, and the
operation is reachable only through `CameraCommandService.SteerFollowAsync`.

- One `ViscaCameraTransport` per Camera. The Maki is a `fixed` source and gets none.
- Both the interface and the transport are **internal** to Core. The app reaches a camera only
  through `CameraCommandService`, whose Actuation guard decides whether a command may be sent
  ([`docs/actuation-guard.md`](actuation-guard.md)); the test assemblies are the only friend assemblies.
- The raw wire layer under them is **internal** too: `IViscaDatagramLink`,
  `UdpViscaDatagramLink`, `ViscaCommands`, `ViscaDatagram`, `ViscaPacketType`, `ViscaReply` and
  `ViscaReplyParser`. No assembly outside Core can name a datagram link or an encoder, so it cannot
  send VISCA bytes around the guard. `OnePathTests` pins that visibility and scans the public Core
  surface for a leak.
- Nothing above the port knows a VISCA byte, a sequence number or a socket.
- Counts are **raw wire counts** (`ushort`). Signed vs unsigned position space and the zoom
  direction are unverified, so the calibration layer, not this module, interprets a count.
- `MoveToAsync`/`ZoomToAsync` return when the command reaches a terminal outcome. A caller may
  fire and forget; the task never throws for a network failure. `QueueFull`, `Offline`,
  `TimedOut`, `BufferFull`, `Rejected`, `Preempted`, `Cancelled` and `Shutdown` are outcomes.

`src/ShoresVid.Core/Cameras/Visca/` holds the wire encoder/parser (`ViscaCommands`,
`ViscaDatagram`, `ViscaReplyParser`), the datagram seam (`IViscaDatagramLink`,
`UdpViscaDatagramLink` over UDP 52381) and the options record.

## The rules, and where each is tested

| Rule | Implementation | Test |
| --- | --- | --- |
| One socket, one command in flight | single dispatcher; stop is the only overlap | `A_second_move_waits_for_the_first_to_complete` |
| At most two outstanding moves | one in flight + one queued; a third is `QueueFull` | `A_third_move_is_refused_while_two_are_outstanding` |
| Paced starts (5 Hz default) | min gap between absolute-move sends | `Absolute_moves_are_paced_instead_of_streamed` |
| Sequence + reply-type correlation | replies routed by echoed sequence; shape decides ACK/completion vs inquiry | `A_reply_with_the_wrong_sequence_is_not_read_as_the_answer`, wire fixtures |
| Length-aware parsing (`90 50`) | 3 bytes = completion, 11 = pan/tilt reply, 7 = zoom reply | `A_three_byte_90_50_payload_is_completion_not_an_inquiry_reply` |
| 100 ms ACK timeout, separate completion timeout | `AckTimeout` / `CompletionTimeout` options | `A_move_that_completes_slowly_is_not_mistaken_for_a_timeout` |
| One idempotent retry, absolute moves only | `MaxAttemptsPerMove = 2`; inquiries are not retried; the port exposes no relative move | `A_lost_command_is_retried_once...`, `A_lost_completion_is_retried_once...`, `An_unanswered_heartbeat_inquiry_is_not_retried` |
| Errors surfaced, not swallowed | `90 60 03` → `BufferFull`; other codes → `Rejected`; both logged | `Buffer_full_is_surfaced_and_never_retried`, `A_camera_error_is_surfaced_and_never_retried` |
| Explicit stop preempts and clears the queue | stop is sent now, queued moves complete `Preempted` | `A_stop_is_sent_now_and_drops_every_queued_move` |
| Follow steering supersedes, never queues | one latest pending Follow tick; older pending/in-flight tick reports `Preempted`; stop clears it | `A_newer_follow_steering_tick_supersedes_the_older_one_instead_of_queueing`, `A_stop_clears_pending_follow_steering_so_it_never_resurfaces` |
| Follow steering uses the documented velocity and absolute zoom forms | PTZ Direct velocity + absolute zoom bytes; zero velocity emits the explicit stop form | `Follow_steering_sends_the_documented_pan_tilt_velocity_and_absolute_zoom`, `A_zero_follow_velocity_sends_the_explicit_stop_and_the_absolute_zoom` |
| Stop is idempotent and reports delivery | repeat calls are safe and still send the stop; the result says whether the camera acknowledged it | `Repeating_a_stop_is_safe_and_still_sends_the_stop` |
| Dispose stops best effort and logs | bounded stop budget, success/failure log | `Dispose_sends_the_stop_best_effort_and_logs_the_outcome`, `Dispose_abandons_queued_moves...` |
| 10 Hz poll cap, one inquiry outstanding | interval gate in `PollCoreAsync` | `Polling_never_exceeds_the_configured_interval`, `One_outstanding_inquiry_is_enforced...` |
| Poll reply validated before use | both replies must parse; position only then published | `A_poll_returns_the_cameras_position_and_publishes_it` |
| Offline from silence; queue cleared | N consecutive failed conversations; backoff probes | `Silence_makes_the_camera_offline...`, `Going_offline_clears_the_queue_and_reconnecting_does_not_resume_it` |
| Never throws on a network error | outcomes + log lines; open failure is a retried state | `An_unreachable_socket_is_a_state_and_a_log_line_not_an_exception` |
| A poisoned UDP socket is reopened | receive error closes the link, then open with backoff | `A_receive_error_reopens_the_link_and_the_heartbeat_recovers` |
| Real socket path | `UdpViscaDatagramLink` against 127.0.0.1 | `A_real_udp_loopback_camera_answers_a_move_and_a_poll` |

Defaults are constructor parameters in `ViscaCameraOptions`, deliberately **not** config keys
(this ticket touched neither `docs/config/schema.md` nor `example.json`): ACK 100 ms, completion
500 ms, pacing 200 ms, poll interval 100 ms, offline after 3 failures, reconnect backoff
250 ms → 2 s, dispose stop budget 500 ms, two outstanding moves. The completion timeout and the
dispose budget are additions to the ticket's 100 ms figure, because a full-travel absolute move
takes seconds and timing it out at 100 ms would report a working camera as broken.

## What the tests prove, and what they cannot

Proven offline:

- the documented command and inquiry datagrams, byte for byte, including the four-nibble
  position encoding, two's-complement pan, the explicit stop, and the `90 4y`/`90 5y`/`90 6y`
  reply shapes;
- correlation by sequence and reply type, with length distinguishing a three-byte `90 50`
  completion from an eleven-byte pan/tilt inquiry reply;
- short, truncated, non-terminated, impossible-nibble, wrong-sequence and non-reply datagrams are
  malformed/stale and ignored, never read as a position;
- pacing, one in flight, the two-move ceiling, one retry for absolute moves, no retry for
  inquiries or camera errors, stop preemption, dispose stop, the poll cap and the offline /
  reconnect transitions;
- the production UDP socket path against a loopback camera.

Not verified — needs a camera:

- that any of these bytes is accepted by a BirdDog X4 Ultra, and that firmware supports absolute
  positioning (`/about` first);
- the inquiry **reply** layout. It is the research note's §2.2 hypothesis
  (`01 11 <len> <seq> 90 50 0p0p0p0p 0t0t0t0t FF` and the four-nibble zoom form), pinned by
  fixtures only. A real reply that uses five nibbles or a different prefix will be logged as
  malformed and dropped, not misread;
- ACK and completion timing, the safe absolute-move rate, whether buffer-full appears at two
  in-flight commands, and whether a second absolute move blends or supersedes the first;
- signed vs unsigned position space, its zero, and zoom direction; the transport carries raw
  counts precisely so it does not invent an answer.

## The captures that settle the OUTSTANDING items

All of these are research §10 steps; this module only needs the first three to stop guessing:

| Unknown | Capture / measurement |
| --- | --- |
| Inquiry reply layout | research §10 step 3: send `81 09 06 12 FF` and `81 09 04 47 FF`, record both replies in Wireshark (`udp.port == 52381`); pin the bytes as new fixtures and change `ViscaReplyParser` |
| Position space and counts/degree | §10 steps 4–5: four absolute moves (`0x0000`, `0x8000`, `0x4000`, `0xFFFF`) and a protractor sweep; record the sign and the slope |
| Absolute positioning works at all | §10 step 2: `/about` firmware, then one absolute move; a `90 60 02` reply means the command is rejected |
| ACK / completion latency, safe rate | §10 step 8: 20 timed moves, then 2/5/10/20 Hz bursts counting `90 60 03`; raise `CommandPacing` and lower `CompletionTimeout` only from the result |
| Buffer-full threshold | §10 step 8: the rate at which `90 60 03` first appears; the transport currently stays at one in flight, so it should not cause it |
| Second in-flight move blends or supersedes | research §10 step 8 capture, plus a two-move test with an optical reference; the transport assumes supersede and keeps one in flight |
| Command → first motion, preview latency | research §7.1 A/B/C; informs the Follow horizon, not this module's pacing |
| Whether two controllers contend | §0.1/§5.4; ADR 0001 already keeps ShoresVid the only writer |

## Deviations and decisions worth knowing

- **One in flight, two outstanding.** The ticket said both "one in-flight command per camera" and
  "a queue with at most 2 in-flight commands". The camera has two sockets, so two *outstanding*
  (one in flight, one queued) honours both sentences without ever risking buffer-full. The queue
  ceiling is the constructor option `MaxOutstandingMoves`.
- **Stop bypasses pacing and the queue.** A stop that waited 200 ms behind an absolute move would
  not be a stop. It is still one datagram on the same socket and is still correlated by sequence.
- **Offline clears `LastPosition`.** A position read before the camera went silent is not a fact
  about now. Poll failures and command timeouts both feed the consecutive-failure counter.
- **No App wiring.** `ShoresVid.App` does not construct a transport; the module is a library seam
  for the Follow and operator-screen tickets. Nothing in `tools/ShoresVid.Calibration` is used by
  production code.
- **No config change from this ticket.** Every timing is a `ViscaCameraOptions` constructor
  parameter with a safe default; nothing was added to `docs/config/schema.md` or `example.json`.
  (The integration merge brought an unrelated `example.json` change from the previews ticket.)
