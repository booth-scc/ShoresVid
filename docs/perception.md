# Perception — Preview frames to person observations

Ticket: [#33](https://github.com/booth-scc/ShoresVid/issues/33), part of the Follow runtime map
[#29](https://github.com/booth-scc/ShoresVid/issues/29). Model artefacts and provenance are ticket
[#32](https://github.com/booth-scc/ShoresVid/issues/32). Code:
[`src/ShoresVid.Core/Previews/`](../src/ShoresVid.Core/Previews/) and
[`src/ShoresVid.Core/Perception/`](../src/ShoresVid.Core/Perception/).

This page covers the Core perception path; the Core Follow runtime that consumes it is ticket #35
([`FollowRuntime`](../src/ShoresVid.Core/Follow/FollowRuntime.cs)), while the Follow button and
operator-screen wiring are ticket #36. Nothing here is a claim that Follow has run on the rig, a
Camera or the livestream PC's GPU from this ticket: the deterministic tests run offline, and the
on-disk check exercises the checked-in ONNX models when they are present. The research numbers are
in [`docs/research/follow-perception.md`](research/follow-perception.md).

## The Preview tap

`PreviewEngine` still owns exactly one NDI receiver per Camera. Each receiver also feeds a bounded
[`PreviewFrameTap`](../src/ShoresVid.Core/Previews/PreviewFrameTap.cs):

- the tap holds at most **one** copied 640×360 BGRA/BGRX frame, replacing an older frame and counting
  it in `ReplacedFrames` (never a queue);
- the tile's `PreviewFrame` is copied, never consumed or disposed by the tap, so the tile keeps
  drawing;
- `TryTakeLatest(maxAge)` / `WaitForLatestAsync` hand the consumer a copy it owns and must dispose
  before its tick ends; a frame older than `maxAge` is discarded and yields no frame;
- asking `PreviewEngine.FrameTap(cameraId)` never creates a receiver, and asking twice returns the same
  tap.

The tap is fed from the same receiver used by the tile; a following Camera never opens a second
receiver. Cameras that are not following run no inference.

## The perception pipeline

`PerceptionEngine` opens the two checked-in models in the app's `Models` folder:

| Model | File | Role | Licence |
| --- | --- | --- | --- |
| YOLOX-nano | `yolox_nano_person_416.onnx` | person detector, 1×3×416×416 BGR 0–255 letterboxed with 114 | Apache-2.0 |
| RTMPose-M | `rtmpose_m_256x192.onnx` | COCO-17 pose, 1×3×256×192 RGB ImageNet-normalized person crop | Apache-2.0 |

Runtime: ONNX Runtime **1.24.4** from the `Microsoft.ML.OnnxRuntime.DirectML` package (with
`Microsoft.ML.OnnxRuntime.Managed` and `Microsoft.AI.DirectML` 1.15.4). The DirectML execution
provider is tried first; if it cannot be opened the session selection falls back to the CPU
execution provider and logs the reason. The fallback path is tested with a fake session factory that
refuses DirectML; the real on-disk check uses DirectML when available and accepts a reasoned CPU
fallback on a machine without it.

For each following Camera, one background worker reads that Camera's tap:

- **detector every third frame** (frame indices 0, 3, 6, …): letterbox the 640×360 Preview into
  416×416, run YOLOX, decode the 3549 anchors over strides 8/16/32 with NMS, clamp boxes to the
  640×360 frame;
- **pose every second frame** (frame indices 0, 2, 4, …): expand the latest person box by 1.25 to the
  192:256 aspect, bilinearly resize and normalize the crop, run RTMPose-M, decode SimCC argmax
  keypoints back into 640×360 frame pixels;
- observations update on the pose frames, which is about 15 Hz for a 30 fps Preview. A fresh frame
  with no detected person is an updated empty list; a detector-only skip frame is no update.

A `PersonObservation` carries the `PersonBox` (left, top, right, bottom), its centre (`CentreX`,
`CentreY`), `Height`, detector `Confidence`, the 17 `Keypoints` in frame pixels, and `EyeLineY` from
the confident eye keypoints, then the nose, then the same 10% head-top fallback
`TargetObservation` uses when a crop has no pose. `ToTargetObservation()` maps it to the Follow
controller's observation type.

## Pre-warm, unavailable reasons and failures

ONNX sessions compile on the DirectML provider slowly on first load, so `PerceptionEngine.Open`
starts a background pre-warm thread during `OperatorSession.Start` and returns immediately; the
`Warmup` task completes with the resulting availability. No ONNX work runs on the UI or steering
thread.

`PerceptionAvailability` has a named status and a plain message:

| Status | Meaning |
| --- | --- |
| `WarmingUp` | sessions are still being prepared; not ready yet |
| `Ready` | both models loaded; `Provider` is `DirectMl` or `Cpu` |
| `ModelMissing` | a checked-in model file is absent; names the file and folder |
| `ModelCorrupt` | a model file exists but ONNX Runtime could not load it |
| `RuntimeUnavailable` | the ONNX Runtime native library or provider could not be loaded |
| `Faulted` | another setup failure; the message names it |

A non-ready state never throws at app start: manual controls, Previews and Shots keep working, and
`OperatorSession` still opens.

Frame handling on the worker is fail-safe:

- a frame older than the 2 s staleness window is discarded (logged once per stale run) and produces
  no observation;
- a slow frame (over the 120 ms threshold) is logged as `perception.frame.slow` and reported as no
  observation;
- a perception exception is logged once (until a later frame succeeds) as `perception.fault`, its
  Camera's latest observation is cleared, and the worker keeps running; it never crashes the screen
  and never blocks `LatestObservations`. With no observation the Follow runtime (ticket #35) has
  nothing to steer by and must hold/stop;
- `LatestObservations(cameraId, maxAge)` is a non-blocking read of the latest fresh list; it returns
  `null` for a stale or missing frame, a fault, or a Camera that is not following, and an empty list
  for a fresh frame with no person. `StopFollowing` cancels the worker and clears its observation.
- `CameraStatus(cameraId)` is a non-blocking per-Camera health read (`Fresh`, `Stale`, `Faulted`,
  `NotFollowing`) with the fault reason; a fault is reported with its reason so the Follow runtime
  fails closed instead of mistaking it for a Lost person.
- observations carry their torso `Appearance` histogram computed from the same frame, so the
  identity tracker can tell the bound person from a stranger while Lost without the steering loop
  reading the Preview tap.

## Packaging and licences

`ShoresVid.Core` and `ShoresVid.App` reference `Microsoft.ML.OnnxRuntime.DirectML` 1.24.4. The
self-contained publish places `onnxruntime.dll`, `onnxruntime_providers_shared.dll`, `DirectML.dll`
and `Microsoft.ML.OnnxRuntime.dll` inside the app folder beside `ShoresVid.exe`. `build/pack.ps1`
and `build/install.ps1` require those files, the two `Models/*.onnx` files with
`provenance.json`/`LICENSES.md`/`LICENSE-APACHE-2.0.txt`, and the runtime licence files under
`Licenses/`: `ONNX-RUNTIME-LICENSE.txt`, `ONNX-RUNTIME-THIRD-PARTY-NOTICES.txt`,
`DIRECTML-LICENSE.txt`, `DIRECTML-LICENSE-CODE.txt` and `DIRECTML-THIRD-PARTY-NOTICES.txt`.
`NOTICE` carries the credits. No model or runtime is downloaded at run time.

## What the tests prove, and what they cannot

Proven offline:

- the tap is bounded to one frame, copies instead of stealing the tile's frame, refuses stale
  frames, wakes waiters and is shared by the engine's single receiver;
- detector/pose preprocessing and decode on deterministic fixtures (letterbox/pad and BGR 0–255,
  grid decode with NMS, pose crop/aspect/ImageNet normalization, SimCC argmax mapping, eye line with
  keypoints and with no pose);
- missing model, corrupt model, missing runtime and the DirectML→CPU fallback selection path;
- the 3rd/2nd frame schedule, empty-person updates, unsupported geometry, per-Camera following (a
  non-following Camera runs no inference), off-UI-thread pre-warm, non-blocking reads during a slow
  frame, staleness and fault recovery;
- the on-disk check loads both real ONNX models and a deterministic 640×360 person fixture frame
  through a following Camera at the 15 Hz schedule, asserting box, centre, eye line, height,
  confidence and 17 keypoints when the model files are present (skipped with the searched path if
  absent).

Not proven here: accuracy of the models on a real stage at 640×360, DirectML behaviour on the
livestream PC (the on-disk check accepts a reasoned CPU fallback), NDI Preview latency, camera
motion or any end-to-end Follow loop. Those wait for the Pilot and the hardware tickets; no model is
downloaded by any test.
