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
| Follow runtime and geometry | `src/ShoresVid.Core/Follow` | calibration loading and drive gate, Preview geometry, target observation/motion, Framing rule and controller, identity tracker over perception observations, the Follow runtime sessions and steering-count conversion | `CalibrationSet`, `CameraCalibration`, `EstimatedGeometryField`, `CameraSetup`, `PreviewGeometry`, `FramingRule`, `FramingController`, `ControllerOptions`, `FollowRuntime`, `FollowRuntimeOptions`, `IFollowRuntime`, `FollowState`, `FollowCameraState`, `PersonTracker`, `TrackerOptions`, `TrackerState`, `TrackerUpdate`, `FramingPoint`, `SpatialHsvHistogram`, `SteeringConverter`, `SteeringCounts` |
| Safety | `src/ShoresVid.Core/Safety` | stops on quit, Next change, went-Live, lease loss and Follow ends | `CameraSafetySupervisor`, `SafetyOptions`, `SafetyStopCause` |
| Previews | `src/ShoresVid.Core/Previews` | NDI discovery/receive, frame buffers, shutdown, bounded latest-frame tap | `PreviewEngine`, `IPreviewSource`, `PreviewFrame`, `PreviewFrameTap` |
| Perception | `src/ShoresVid.Core/Perception` | ONNX model loading and provider selection, preprocessing/decode, per-Camera schedule, pre-warm, observation snapshots and per-Camera fault status | `PerceptionEngine`, `IPerceptionPort`, `PerceptionAvailability`, `PerceptionStatus`, `PerceptionExecutionProvider`, `PerceptionCameraStatus`, `PerceptionCameraState`, `PersonObservation` |
| Logging | `src/ShoresVid.Core/Logging` | structured events and the rolling file | `IAppLog` |
| Operator screen | `src/ShoresVid.App/Operator` | view models, Follow panel, windows, kiosk | `OperatorSession`, `OperatorScreenViewModel`, `FollowPanelViewModel`, `FollowCameraViewModel` |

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
  with fields and sources recorded, including the conservative 250 ms delay when
  `latencyMs.commandToMotion` is not measured. Counts convert through `mount.positionSpace` and
  home, with tilt inversion from `mount.inverted`. The prediction horizon adds
  `latencyMs.commandToMotion` to the labelled 100 ms Preview budget only when measured, otherwise
  ADR 0005's 250 ms estimate, which is itself labelled `latencyMs.commandToMotion` estimated; the
  position-poll lower bound is never used. Lost forgets velocity and emits the explicit stop.
- **Identity is bound once and kept.** `PersonTracker` is pure Core with no NDI, ONNX or Avalonia
  dependency and no wall clock. It binds the nearest confident complete person to the framing
  point, never a partial or edge detection while a complete person is available; keeps identity by
  a constant-velocity Kalman filter and Hungarian motion assignment on IoU and centre distance,
  with the 3x4 spatial HSV torso histogram only as a tie-breaker for boxes within about 1.5 box
  heights; never switches identity on one ambiguous observation (two consecutive confident
  observations are required); coasts on the prediction for up to one second; reports **Lost** with
  no observation to steer by beyond that; never adopts a different person while Lost; resumes the
  same identity without a jump when it unambiguously reappears; and keeps ambiguous re-appearance
  Lost. The same observation sequence and timestamps produce identical updates.
- **Preview is not Picture.** Tiles and Follow read the NDI Preview; the switcher's program is what
  the congregation sees. The Maki is a fixed source, not a Camera.
- **One receiver per Camera, one bounded tap.** `PreviewEngine` opens one NDI receiver per Camera;
  each receiver feeds a one-frame `PreviewFrameTap` with a **copy** of the Preview frame, so the tile
  keeps its own pooled frame and Follow never opens a second receiver. The tap keeps at most one
  frame, drops stale frames, exposes a non-consuming `HasFreshFrame` freshness check for the Follow
  start prerequisite, and the consumer disposes its taken copy before the tick ends.
- **Perception is Core-only and only for following Cameras.** `ShoresVid.Core.Perception` has no
  Avalonia reference and no NDI handle; it reads the 640x360 BGRA/BGRX Preview grid through the tap.
  ONNX Runtime 1.24.4 DirectML is tried first with a tested CPU fallback; sessions are pre-warmed on
  a background thread at session start. Detector runs every third frame, pose every second frame on
  person crops. Missing/corrupt models or an unusable runtime are a named `PerceptionAvailability`
  reason while the rest of the app opens; stale or missing frames produce no observation; a slow
  frame or perception fault is logged and reported as no observation without blocking the 10 Hz
  steering loop or crashing the screen. `PerceptionCameraStatus` carries a per-Camera fault reason
  for the Follow runtime, and each observation carries its torso `Appearance` for the identity
  tracker. Non-following Cameras run no inference; the app never downloads a model or runtime at
  run time.
- **The Follow runtime owns one session per following Camera, at most two.** `FollowRuntime` is
  pure Core (no Avalonia, no NDI handle, no transport) and groups its optional knobs in
  `FollowRuntimeOptions`; it observes camera connection changes through a `CameraCommandService`
  event rather than reaching for the transports, and reads the guard's reloaded Shot list on each
  retarget. Start checks the switcher, Camera online and reported position, drivable calibration,
  receiving Picture, ready perception and the guard's start policy; a Live or Next==Live start only
  begins on Confirm. Initial pose comes from the reported position through the calibration. The
  10 Hz tick takes the observation or none, steps the controller, converts rates and zoom through
  `SteeringConverter`, and sends only through `CameraCommandService.SteerFollowAsync`; a stale or
  missing Picture is no observation. Lost and stale/missing Picture hold pose and zoom with an
  explicit stop; a perception fault ends Follow with `PerceptionFault` and stops the Camera;
  offline, an unusable switcher and leaving Next/Live end Follow and never resume on return. Manual
  zoom keeps Follow running and retargets the rule to the nearest saved Shot's declared Shot size
  (or logs it unchanged). Nothing starts or stops automatically except leaving Next/Live. The
  per-Camera snapshot and `FollowingCameras` list carry state, Shot size, estimated geometry
  fields/sources, reason, stop cause, horizon basis and rule. Disposal stops and disposes every
  Follow loop before the safety supervisor's Quit stop.
- **The operator screen drives Follow only through the runtime.** The Follow panel calls
  `IFollowRuntime` for Start, Confirm, Cancel and Stop and reads per-Camera snapshots; manual
  controls call `CameraCommandService` through `ICameraCommands` and still act only on the Camera
  on Next. The screen never sees a transport or VISCA byte, renders the guard's Live confirmation
  verbatim, offers Start only on the Camera on Next (never on a fixed source), Stop for every
  following Camera without confirmation, and has no tuning controls. It shows Following, Lost,
  **estimated** geometry and plain refusal/stopped reasons on the panel and tiles, and shows the
  safety supervisor's cause and delivery outcome when a Follow stops. `OperatorSession` wires the
  runtime with the switcher, command service, safety supervisor, Preview frame taps (one receiver
  per Camera) and perception, and disposes the Follow loops before the safety supervisor's Quit
  stop. `Save shot` offers optional `size` (`full`, `waist`, `close`, default unset) and reloads
  the guard's Shot list, which the Follow runtime reads, so a saved size retargets Follow on a later
  manual zoom.
- **The app does not move the switcher.** No staging, no cutting, no aux.

## Where to read next

[`config/schema.md`](../config/schema.md) · [`../calibration/schema.md`](../../calibration/schema.md) · [`actuation-guard.md`](../actuation-guard.md) ·
[`safety.md`](../safety.md) · [`camera-transport.md`](../camera-transport.md) ·
[`previews/bandwidth.md`](../previews/bandwidth.md) · [`perception.md`](../perception.md) · [`operator-screen.md`](../operator-screen.md) ·
[`research/atem-bmdp.md`](../research/atem-bmdp.md) · [`research/birddog-x4-visca.md`](../research/birddog-x4-visca.md)
