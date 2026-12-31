# The Actuation guard

Ticket: [#13](https://github.com/booth-scc/ShoresVid/issues/13). Code:
[`src/ShoresVid.Core/Actuation/`](../src/ShoresVid.Core/Actuation/). The words are
[`GLOSSARY.md`](../GLOSSARY.md)'s (**Actuation guard**, **Camera on Next**, **Camera on Live**,
**Shot**, **Follow**); Follow's operating model is [ADR 0004](adr/0004-follow-belongs-to-the-camera.md),
and the failure paths it closes are [`docs/companion/gaps.md`](companion/gaps.md) 1–9. This page
records only the decisions the ticket had to make; it does not restate them.

## One path

`CameraCommandService` is the only public way to move a Camera. It owns the
`ICameraTransport` instances, and `ICameraTransport`/`ViscaCameraTransport` are **internal** to
`ShoresVid.Core`. So is the raw wire layer: `IViscaDatagramLink`, `UdpViscaDatagramLink`,
`ViscaCommands`, `ViscaDatagram`, `ViscaPacketType`, `ViscaReply` and `ViscaReplyParser`. No other
assembly can name a datagram link or an encoder, so it cannot send VISCA bytes around the guard.
`CameraCommand`'s base constructor is internal, so no other assembly can define a new command kind
that skips the policy; its concrete records (`PanTiltNudge`, `ZoomStep`, `RecallShot`,
`StopCamera`, `StartFollowCommand`) are public and constructible, but they still have to go through
`CameraCommandService`, which evaluates the guard before touching a transport. Follow steering has
its own internal command (`FollowSteer`) and internal transport operation; neither is public, and the
only way to reach them is `CameraCommandService.SteerFollowAsync`. `OnePathTests` asserts the
visibility and scans the public Core surface for a leaked transport, datagram link or encoder; it
also scans every type in the `ShoresVid.Core.Cameras.Visca` namespace and requires it to be
non-public, with `ViscaCameraOptions` as the only justified allow-list entry (configuration, not
wire code). `ShoresVid.Core.Tests` and `ShoresVid.App.Tests` are the only friend assemblies:
Core.Tests exercises the transport internals, and App.Tests reads the guard's injected calibration
in the app composition test. The production App assembly is not a friend.

## The policy

- **Stop** always passes through to the transport, whatever the switcher or camera is doing. The
  transport reports the outcome.
- **Operator commands** (pan/tilt nudge, zoom, Shot recall, start Follow) act only on the Camera on
  **Next**. A Camera that is neither Next nor Live is refused.
- **The Camera on Live** — including both sides of an `InTransition` phase — returns
  `NeedsConfirmation`. The prompt names the camera, the exact command and the effect on the Live
  picture, and says Cancel leaves the camera untouched. The token is single-use, bound to that
  camera and command, and expires **5 s** after it is issued. Confirming re-evaluates the switcher
  first, then applies exactly the named command; Cancel, an unknown token or no token is a no-op.
- **Refused** (fail closed, never open): an `Unknown` or disconnected switcher, a camera that is
  offline or still connecting, an unknown camera id, a fixed source, a Shot that is unknown,
  belongs to another camera or has not been saved, and a relative move without a reported position
  or outside the transport's range. Every refusal says which camera and why; none is silent.
- **Recall is guarded exactly like a move.** It is a pan/tilt move followed by a zoom when the
  pan/tilt is accepted; a Live recall takes the same confirmation as a nudge.
- **Follow.** The guard tracks the following Camera and the Shot size it is holding. A manual
  pan/tilt nudge or Shot recall ends that Camera's Follow and sends an explicit stop with the
  `VolunteerStop` cause; a manual zoom keeps it running and retargets the nearest saved Shot's
  declared `size` (`full`, `waist`, `close`), or keeps the current size and says **unchanged** when
  that Shot has no declared size. The operator screen's `Save shot` offers that optional size
  (`size` defaults to unset) and reloads the guard's Shot list, so a saved size retargets Follow on
  a later manual zoom without a restart. "Nearest saved Shot" is the prototype's model, not a rule
  invented here: see [`prototypes/operator-screen.md`](prototypes/operator-screen.md) §"The model
  the screen is testing", item 5. The guard exposes the following state (`FollowShot`,
  `FollowShotSize`) to the Follow runtime; both are internal. Starting Follow on Live takes the
  same confirmation (ADR 0004), on Next it does not. A Camera left behind by a Cut or staging
  change ends Follow and is stopped with `LeftNextOrLive`; an unknown or disconnected switcher ends
  Follow and stops it with `SwitcherUnknown`. A command prune fallback also logs the same
  `actuation.follow.stopped` event.
- **Follow steering** has its own entry point: exempt from the confirmation, but refused unless the
  Camera is following, is Next or Live, the switcher is usable, the Camera is online and the target
  is inside the calibrated travel. Travel comes from the Camera's calibration, not raw wire limits:
  the reported pan/tilt counts are converted through the declared position space, home, counts per
  degree and mount inversion, and a velocity direction that pushes at or past a calibrated end stop
  is refused with no movement; the absolute zoom target must lie within `0..zoom.maxPosition`. A
  zero pan/tilt velocity stop tick is not blocked at an end stop. A tick carries signed pan/tilt
  velocity codes and an absolute zoom position. A refused tick moves nothing and is logged as
  `actuation.refused`; only a policy refusal (setting, switcher or offline) ends Follow, while a
  travel or calibration refusal leaves it running. Steering never ends a permitted Follow. A
  cause-initiated stop (a Cut or staging change, unknown switcher, offline Camera) is dispatched
  without blocking the event handler, and the task is observed so its delivery or a fault is
  reported as `safety.stop` with the cause and outcome rather than discarded.
- **Stop Follow** always passes without a confirmation, including a following Camera on Live that is
  not on Next. It ends the binding and sends the explicit stop with cause `VolunteerStop`, reporting
  the delivery outcome rather than assuming it. Every Follow ending writes one structured
  `safety.stop` event carrying the cause (`VolunteerStop`, `LeftNextOrLive`, `SwitcherUnknown`, the
  runtime's `PerceptionFault`, or the reused `Offline` and `Quit`).
- **The operator screen drives the guard only through its ports.** The Follow panel calls
  `IFollowRuntime` (the session's `FollowRuntime`) for Start, Confirm, Cancel and Stop; the runtime
  calls `CameraCommandService` for the guard's policy, and manual controls call the same service
  through `ICameraCommands`. Start on the Camera on Next starts without confirmation; Start when
  that Camera is also Live (`Next == Live` or a transition) returns the guard's confirmation, which
  the screen renders verbatim. Cancel is the guard's no-op and promises nothing moved; Confirm
  starts Follow without arming manual controls. Stop is reachable for every following Camera
  (including Live-not-Next), needs no confirmation and shows the supervisor's cause and delivery
  outcome in the notice. The screen never sees a transport or VISCA byte and has no Follow tuning
  controls.

## Units and copy

Nudges and zooms are **raw transport counts**, the same units as a Shot in the config. The research
note leaves pan sign, tilt inversion and zoom direction unverified, so the guard says
`pan +120 counts` rather than *right* and `zoom +80 counts` rather than *in*: naming a direction
would be an invented hardware fact. The prototype's right/left/in/out copy is deliberately not
copied until calibration settles the signs. The volunteer-facing confirmation copy follows the
prototype's structure (`CAM-1 IS ON LIVE`, the exact command, the effect on the Live picture, a
Cancel that promises to leave the camera alone); no volunteer has read this copy yet — ticket #8
owns that protocol.

The prototype allows one confirmation per Live move; this ticket asks for **per command**, so
every Live move, zoom, recall or Follow start asks again. That is the stricter reading.

## Logging

Every refusal, confirmation request, confirmation acceptance/cancellation, applied command and
Follow stop — including the prune a Cut leaves behind — is one structured event
(`actuation.refused`, `actuation.confirmation.requested`, `actuation.confirmation.accepted`,
`actuation.confirmation.cancelled`, `actuation.applied`, `actuation.follow.stopped`). Each carries
`camera`, `command`, `switcher-phase`, `reason` and `outcome`; Follow stops also carry `cause`, and
applied events carry the transport results. The supervisor's `safety.stop` event carries the same
cause and the delivery outcome. When the session cannot load the calibration file named by
`calibrationFile` — missing after config validation, unreadable or malformed — it logs
`calibration.load.failed` with structured `path` and `reason` fields and still opens the screen
without calibration; guarded Follow steering then refuses with no calibration loaded. The message
is volunteer-facing text, so gaps §8's "the next session can read it" is satisfied by fields, not
by parsing prose.

## What is not here

No ATEM client, no camera and no volunteer were involved; the tests use a fake `ISwitcherState`,
fake transports and a manual `TimeProvider`. The Core Follow runtime
([`FollowRuntime`](../src/ShoresVid.Core/Follow/FollowRuntime.cs)) drives the binding, steering,
stop path and safety causes over the guard's entry points; it never bypasses the guard. One
confirmation may be waiting at a time; issuing another replaces it. The guard is a library seam;
the operator screen ([#16](https://github.com/booth-scc/ShoresVid/issues/16),
[`operator-screen.md`](operator-screen.md)) drives manual commands through `CameraCommandService`
and Follow through `IFollowRuntime` (which calls the same service), and reads camera link state
and Follow snapshots; it never sees a transport.
