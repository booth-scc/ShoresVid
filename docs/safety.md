# The safety model

Ticket: [#14](https://github.com/booth-scc/ShoresVid/issues/14). Code:
[`src/ShoresVid.Core/Safety/`](../src/ShoresVid.Core/Safety/). The words are
[`GLOSSARY.md`](../GLOSSARY.md)'s (**Safety stop**, **Follow**, **Camera on Next**, **Camera on
Live**), and the failure it closes is [`docs/companion/gaps.md`](companion/gaps.md) G1: a held move
that keeps the air picture moving across a Cut. This page records the model, the timeouts and the
limits; the Actuation guard's policy is in [`docs/actuation-guard.md`](actuation-guard.md).

## The rule

A Camera is never left moving. `CameraSafetySupervisor` is the one owner of *why* a Camera stopped:
it turns each trigger into a stop with a named cause, logs it once, and reports whether the camera
acknowledged it. The operator screen says the cause; it does not infer it from the last button.

| Trigger | Cause | What is stopped |
| --- | --- | --- |
| The app closes; the supervisor is disposed | `Quit` | every Camera, once, inside one 2 s budget |
| The switcher's Next moves away from the held Camera | `NextChanged` | the manual move on the old Camera on Next |
| The held Camera becomes Live (a Cut or Fade) | `WentLive` | the manual move; a running Follow is exempt (ADR 0004) |
| The volunteer releases the control | `Released` | the held move, immediately |
| No renewal arrives for 500 ms | `LeaseLost` | the held move |
| The Camera's control link goes offline | `Offline` | the Camera, best effort; queued motion never resumes; a running Follow ends |
| The volunteer stops Follow, or a manual pan/tilt or Shot recall ends it | `VolunteerStop` | the following Camera, with reported delivery |
| A following Camera leaves Next and Live after a Cut or staging change | `LeftNextOrLive` | the following Camera, with reported delivery |
| The switcher becomes unknown or disconnected while a Camera is following | `SwitcherUnknown` | every following Camera, with reported delivery |
| Perception faults while a Camera is following | `PerceptionFault` | the following Camera; Follow ends with the fault named |
| The app closes | `Quit` | every Follow ends and every Camera is stopped once inside one 2 s budget |

A **held move** is a lease the caller owns. `BeginHold(cameraId)` starts it, the screen's ~10 Hz
loop calls `Renew(cameraId)` while the key or button is held, and `ReleaseAsync(cameraId)` ends it.
Renewal is not a command: a lease that lapsed does not resurrect. `StopAsync(cameraId, cause)` and
`StopAllAsync(cause)` are the explicit forms for pause, reset or close. The screen may also pass a
cause through; the supervisor remains the only owner of the record.

## Timeouts and bounds

- **Lease lifetime 500 ms**, renewed by the caller at **~10 Hz**. This is a backstop for a lost
  key-up or a busy UI, not the normal way a move ends.
- **Shutdown budget 2 s in total**, not per Camera. Stops run concurrently. A transport that
  ignores cancellation still cannot hold shutdown past the budget; the stop is reported
  `Undelivered` and shutdown returns.
- Both are `SafetyOptions` constructor values with safe defaults. No config key was added.
- Stops are **idempotent**: at most one command per cause for one motion, so a release followed by
  the lease timer sends one stop, not two. A new hold opens a new motion and a new stop.
- A stop is **reported, never retried**: `Delivered` (the camera acknowledged it) or `Undelivered`
  (with the transport's reason). There is no blind retry loop. A `Stopped` event carries the same
  outcome to the screen; it is raised on the thread that noticed the trigger, so the screen
  marshals it to its own thread.
- Every stop is one `safety.stop` log event naming the camera, the cause and the delivery outcome;
  every ending of Follow writes one such event with its cause, and the Follow binding is removed
  before the stop is sent so no later tick can continue moving. Going offline logs `safety.offline`,
  and coming back logs `safety.online` (no queued motion is resumed). On quit the Follow runtime
  stops and disposes its 10 Hz loops and perception workers before the supervisor's single 2 s
  Quit stop pass, so the budget covers every Camera.
- The Follow endings are owned by the guard/service and reported through the supervisor when one is
  attached (its `Stopped` event carries the cause to the screen). Without a supervisor, the camera
  service still sends the explicit stop and writes the same structured `safety.stop` event.

## The switcher seam

`ISwitcherState` now raises `Changed` with the same snapshot `Current` would return. It is a
notification only; the guard still evaluates every command against the switcher at the moment of
the command. `AtemSwitcher` raises it after a state packet, a session change and a disconnect, and
catches an observer's exception so the ATEM loop survives it.

## What software can and cannot detect

Detected: the switcher's Next and Live, the transport's `CameraConnectionState`, the caller's
release and renewal, and the stop's acknowledgement (or its absence).

Not detected: whether the lens is actually still. VISCA over IP is UDP and connectionless, so
`Online` means the camera answered recently; a stop that was sent and acknowledged proves only that
the camera answered, not that a motor has finished decelerating. A camera moved by another
controller (Companion, the BirdDog web UI, another VISCA client) is invisible here. No camera was
moved for this ticket; all of it is exercised against fake transports and a manual clock.

The screen's pad and zoom buttons are **press-and-hold** controls, so every cause above has a product
path. Pointer-down calls `BeginHold`, the screen repeats an absolute nudge every 200 ms and renews
the lease at 10 Hz, and pointer-up or a lost capture calls `ReleaseAsync`. `NextChanged`, `WentLive`,
`LeaseLost`, `Released` and `Offline` therefore all reach the screen's notice line. The 200 ms repeat
interval is uncalibrated: no held nudge has been sent to a camera, and it is a placeholder for the
first rehearsal.

## What is not here

No operator-screen Follow panel yet: the Core Follow runtime owns the sessions and drives the
guard's steering seam; this module honours ADR 0004's exemption when a following Camera goes Live
and owns the Follow stop causes above. The screen's wording for each cause lives in
[`operator-screen.md`](operator-screen.md) and
[`operator-screen-failure-states.md`](operator-screen-failure-states.md).
