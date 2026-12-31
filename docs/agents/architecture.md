# Code map for the v1 build

Read this before exploring `src/`. It names each module, the seam other code is allowed to use,
and the invariants a change must not break. The product docs hold the detail; this page is the
signpost, not a replacement.

## Modules

| Module | Path | Owns | Public seam |
| --- | --- | --- | --- |
| Configuration | `src/ShoresVid.Core/Configuration` | the config file, validation, data paths, Shot saving | `AppBootstrap`, `ShoresVidConfig`, `ConfigError`, `ShotStore`, `AppPaths` |
| Switcher | `src/ShoresVid.Core/Switcher` | ATEM Live/Next, transitions, fail-closed unknown | `ISwitcherState`, `SwitcherSnapshot`, `AtemSwitcher`, `SwitcherInputMap` |
| Cameras | `src/ShoresVid.Core/Cameras` | VISCA wire, pacing, positions, stops | `CameraPosition`, `CameraConnectionState` — **the transport itself is internal** |
| Actuation | `src/ShoresVid.Core/Actuation` | the Actuation guard, guarded Follow steering and the one command path | `CameraCommandService`, `CameraCommand` records, `CommandOutcome` |
| Follow geometry | `src/ShoresVid.Core/Follow` | calibration loading and drive gate, Preview geometry, target observation/motion, Framing rule and controller | `CalibrationSet`, `CameraCalibration`, `CameraSetup`, `PreviewGeometry`, `FramingRule`, `FramingController` |
| Safety | `src/ShoresVid.Core/Safety` | stops on quit, Next change, went-Live, lease loss and Follow ends | `CameraSafetySupervisor`, `SafetyOptions`, `SafetyStopCause` |
| Previews | `src/ShoresVid.Core/Previews` | NDI discovery/receive, frame buffers, shutdown | `PreviewEngine`, `IPreviewSource`, `PreviewFrame` |
| Logging | `src/ShoresVid.Core/Logging` | structured events and the rolling file | `IAppLog` |
| Operator screen | `src/ShoresVid.App/Operator` | view models, windows, kiosk | `OperatorSession`, `OperatorScreenViewModel` |

Wiring: `Program` → `AppBootstrap.Load` → `OperatorSession.Start` → the modules above. `Core` has no
Avalonia reference; the app is a thin shell over its view models.

## Invariants

- **The guard is the only way to a camera.** `CameraCommandService` owns the transports; the raw
  VISCA types are internal, and Follow steering (`FollowSteer`) is internal and reachable only
  through the guard's `SteerFollowAsync`. A new public type under `Cameras.Visca` must justify itself
  in `ViscaCommandSurfaceTests`.
- **A Follow ending is an explicit stop.** Volunteer stop, manual pan/tilt, Shot recall, leaving
  Next/Live, an unknown switcher, offline and quit all remove the binding and send one stop with a
  named safety cause and delivery outcome; steering never leaves a velocity command running.
- **Fail closed.** Switcher `Unknown`/`Disconnected`/`Connecting`, a camera offline, or a transition
  refuses manual commands. A stop is always permitted.
- **Live moves need a confirmation.** Single use, bound to the camera and command, five seconds.
- **Live and Next are the switcher's, not the app's.** Companion cuts; ShoresVid reads. A **Cut or
  Fade swaps** them — the outgoing Live becomes Next — but a program-direct key changes only Live
  and leaves Next where it was. The app reads both buses and never infers Next from the outgoing
  Live (`GLOSSARY.md`). The controls follow Next, so the Live confirmation is reachable only while
  Next and Live name the same Camera.
- **A camera is never left moving.** Safety stops carry a cause; queued motion does not resume after
  an offline camera returns.
- **Follow geometry is pure Core and labelled.** The Follow module has no Avalonia, NDI or throwaway
  prototype-project reference. Its calibration loader never substitutes reference defaults: a null
  stays missing and `CameraCalibration.MissingMeasuredFields` names every refusal field; the Maki is
  fixed and never drivable. A measured `zoom.hfovDegrees` table wins over the declared curve and a
  measured `speed` wins over `speedEstimate`; any declared estimate marks the geometry **estimated**
  with fields and sources recorded. Counts convert through `mount.positionSpace` and home, with tilt
  inversion from `mount.inverted`. The prediction horizon adds `latencyMs.commandToMotion` to the
  labelled 100 ms Preview budget only when measured, otherwise ADR 0005's 250 ms estimate; the
  position-poll lower bound is never used. Lost forgets velocity and emits the explicit stop.
- **Preview is not Picture.** Tiles and Follow read the NDI Preview; the switcher's program is what
  the congregation sees. The Maki is a fixed source, not a Camera.
- **The app does not move the switcher.** No staging, no cutting, no aux.

## Where to read next

[`config/schema.md`](../config/schema.md) · [`../calibration/schema.md`](../../calibration/schema.md) · [`actuation-guard.md`](../actuation-guard.md) ·
[`safety.md`](../safety.md) · [`camera-transport.md`](../camera-transport.md) ·
[`previews/bandwidth.md`](../previews/bandwidth.md) · [`operator-screen.md`](../operator-screen.md) ·
[`research/atem-bmdp.md`](../research/atem-bmdp.md) · [`research/birddog-x4-visca.md`](../research/birddog-x4-visca.md)
