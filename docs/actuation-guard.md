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
`CameraCommandService`, which evaluates the guard before touching a transport. `OnePathTests`
asserts the visibility and scans the public Core surface for a leaked transport, datagram link or
encoder; it also scans every type in the `ShoresVid.Core.Cameras.Visca` namespace and requires it to
be non-public, with `ViscaCameraOptions` as the only justified allow-list entry (configuration, not
wire code). `ShoresVid.Core.Tests` is the only friend assembly, because the transport's own tests
need to construct one.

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
- **Follow.** The guard tracks the following Camera. A manual pan/tilt nudge or Shot recall ends
  that Camera's Follow; a manual zoom leaves it running and reports the nearest saved Shot it now
  holds. "Nearest saved Shot" is the prototype's model, not a rule invented here: see
  [`prototypes/operator-screen.md`](prototypes/operator-screen.md) §"The model the screen is
  testing", item 5. The guard records the id (`FollowShot`) for the Follow runtime that does not
  exist yet; `FollowShot` is internal and only a test reads it, so no production screen shows or
  consumes that value today. Starting Follow on Live takes the same confirmation (ADR 0004), on Next
  it does not. A camera left behind by a Cut stops following the next time the guard evaluates a
  command, and that prune logs the same `actuation.follow.stopped` event as a manual stop, with its
  own reason.
- **Follow steering** has its own entry point: exempt from the confirmation, but refused unless the
  Camera is following and is Next or Live. It never ends Follow.

## Units and copy

Nudges and zooms are **raw transport counts**, the same units as a Shot in the config. The research
note leaves pan sign, tilt inversion and zoom direction unverified, so the guard says
`pan +120 counts` rather than *right* and `zoom +80 counts` rather than *in*: naming a direction
would be an invented hardware fact. The prototype's right/left/in/out copy is deliberately not
copied until calibration settles the signs. The volunteer-facing confirmation copy follows the
prototype's structure (`CAM-1 IS ON LIVE`, the exact command, the effect on the Live picture, a
Cancel that promises to leave the camera alone); no volunteer has read this copy yet — ticket #8
owns that protocol.

The prototype allows one confirmation per Live takeover; this ticket asks for **per command**, so
every Live move, zoom, recall or Follow start asks again. That is the stricter reading.

## Logging

Every refusal, confirmation request, confirmation acceptance/cancellation, applied command and
Follow stop — including the prune a Cut leaves behind — is one structured event
(`actuation.refused`, `actuation.confirmation.requested`, `actuation.confirmation.accepted`,
`actuation.confirmation.cancelled`, `actuation.applied`, `actuation.follow.stopped`). Each carries
`camera`, `command`, `switcher-phase`, `reason` and `outcome`; applied events also carry the
transport results. The message is volunteer-facing text, so gaps §8's "the next session can read
it" is satisfied by fields, not by parsing prose.

## What is not here

No ATEM client, no camera and no volunteer were involved; the tests use a fake `ISwitcherState`,
fake transports and a manual `TimeProvider`. There is no perception runtime behind Follow — the
binding and interlock are the seam the Follow ticket will drive. One confirmation may be waiting at
a time; issuing another replaces it. The guard is a library seam; the operator screen
([#16](https://github.com/booth-scc/ShoresVid/issues/16), [`operator-screen.md`](operator-screen.md))
drives it through `CameraCommandService` and reads camera link state, never a transport.
