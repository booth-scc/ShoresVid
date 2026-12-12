# Follow perception: what runs on the livestream PC

Research for issue [#3](https://github.com/booth-scc/ShoresVid/issues/3), on 2026-12-08. Numbers are measured on the livestream PC unless they are attributed to vendor documentation. The spike projects that produced the measurements are in [`spike/`](../../spike/README.md).

Machine, read from the PC: Windows 11 Pro 26300, i7-12700KF (12C/20T), 32 GB, NVIDIA GeForce RTX 5060 8 GB (driver 610.88, CUDA UMD 13.3, `compute_cap` **12.0** = Blackwell sm_120), .NET SDK 10.0.404 / runtime 10.0.15, NDI 6 Tools with `NDI_RUNTIME_DIR_V6=C:\Program Files\NDI\NDI 6 Tools\Runtime`.

## Verdict

**Build Follow on this:**

| Layer | Choice | Cost on this PC |
| --- | --- | --- |
| NDI receive | NDI 6 runtime (`Processing.NDI.Lib.x64.dll`) through a ~250-line owned P/Invoke façade, `bandwidth=lowest`, `color=BGRX_BGRA` | 1.1 % of one core per preview; frames arrive 640×360 BGRA @ 30 fps |
| Person detection | YOLOX-nano (Apache-2.0) exported to ONNX at 416×416 — measured; re-export at 640×640 (≈2.5–3 ms) or move to RTMDet-nano if small-person recall is short | 1.3–1.7 ms per frame on DirectML |
| Pose | RTMPose-M 256×192 SimCC, ONNX | 1.5 ms per person crop on DirectML (11 ms on CPU) |
| Runtime | ONNX Runtime 1.24.4 + DirectML EP (NuGet `Microsoft.ML.OnnxRuntime.DirectML`) | whole per-camera frame: **5.0 ms p50, 5.7 ms p95** |
| Identity | Kalman/IoU association with an OSNet-x0.25 appearance embedding as the tie-breaker; colour histogram only as a degraded fallback | ~1–2 ms per ambiguous crossing *(to be measured after export)* |
| Control | VISCA-IP at 10 Hz, velocity commands with dead zone and easing | < 1 ms on the LAN |

**"Build Follow on this, at this frame rate, expect this much lag":** perception at 15 Hz per camera (30 fps input, pose every second frame, detection every third), framing output at 10 Hz, four cameras cost ~30 % of one GPU queue and ~5 % of one CPU core. Expect **~110 ms from photons to VISCA command** and **150–250 ms until the camera has visibly moved**, because NDI|HX3 preview alone is ~100 ms glass-to-glass and the camera's own pan/tilt mechanics are the rest. Follow therefore has to steer on a predicted position, not on the last frame.

---

## 1. NDI receive from .NET

### What exists

| Option | Verdict | Evidence |
| --- | --- | --- |
| Official NDI 6 "C# bindings" | **Do not depend on it as a package.** The SDK download contains examples and (per the wrappers built on it) a managed C# wrapper, but the NDI documentation has no page for a .NET binding, there is no NuGet package from Vizrt, and the wrapper is not versioned independently of the SDK. | NDI docs answer "does not identify an official C#/.NET binding"; nuget.org search for NDI returns no Vizrt package |
| Community wrappers (`NDILibDotNetCoreBase`, `NDILibDotNet6`, …) | **Reject.** Single-maintainer, ~10 k downloads each, no licence expression on the package, tied to whatever SDK version they last copied. | nuget.org registration data |
| Own P/Invoke façade | **Chosen.** Six structs, ~15 entry points, pinned to the NDI 6 ABI. Measured working against the installed 6.4 runtime today. | `spike/NdiProbe` — enumerated sources in 206–320 ms, received frames |
| DirectShow filter in the SDK | Reject for Follow: it is a WPF playout path, adds a frame of buffering, and gives no control of bandwidth mode or colour format. | NDI docs, "Windows DirectShow Filter" |

The ABI risk of P/Invoke is real but bounded and testable: the structs are documented parameter-by-parameter in the SDK's *Frame Types* page, and the probe validated `xres/yres/FourCC/stride/frame_rate` against a live stream on the first try. Pin the runtime DLL version in the installer and assert on startup that the exports we use exist (`NDIlib_recv_capture_v3` is the canary); if NDI ever breaks the ABI, the app fails at launch with a clear message instead of decoding garbage.

One integration gotcha found: the probe process does not exit after `NDIlib_recv_destroy` + `NDIlib_find_destroy`; the spike calls `Environment.Exit(0)`. The app runs the teardown on a background thread with a bounded wait, then finishes safety stops and the log flush. Once a runtime session was opened it exits the process with `Environment.Exit` after that flush, even when every destroy call returned; the timeout case does the same. A teardown that returns inside the wait is not evidence that the process can exit by itself, and the on-disk test asserts that the exit is still requested.

### What the low-bandwidth preview actually is

Officially *(vendor doc)*, NDI|HX3 has a **proxy stream at 640×360, 25/30p, ≤ 3 Mbps**, for every source resolution — 1080i, 1080p60 and 4K60 alike ([NDI HX3 h.264 bandwidth table](https://docs.ndi.video/all/getting-started/white-paper/bandwidth/ndi-hx3-h.264-8bit-4-2-0)). So yes: **the preview downscales, and it downscales to 640×360 regardless of what the camera is set to.**

Measured on this LAN against a 1080p full-NDI sender (ProPresenter on the Mac mini):

| | `bandwidth=highest` | `bandwidth=lowest` |
| --- | --- | --- |
| Resolution | 1920×1080 | **640×360** |
| FourCC | BGRA (asked BGRX_BGRA) | BGRA |
| Stride / frame size | 7680 B / 7.91 MiB | 2560 B / 0.88 MiB |
| Rate | 29.8 fps | 30.0 fps |
| Receive CPU | 6.7 % of one core | 1.1 % of one core |
| Capture-call wait | 33.5 ms p50 (frame cadence) | 33.4 ms p50, 36.6 ms p95 |

Four previews therefore cost ~12 Mbps of network and ~5 % of one core. That is nothing on the church's 1 GbE link; there is no reason to economise further.

Two consequences for framing maths:

- **Pixel → angle is a per-pixel constant**, not a resolution problem. 640 px across the X4 Ultra's 60° horizontal field is **0.094°/px** at wide; at full tele (3.5° HFOV) it is 0.0055°/px. RTMPose keypoint jitter of ±2 px is 0.19° at wide — inside any sane dead zone. Pose precision is not the bottleneck; the ~100 ms transport delay is.
- **Detection of a small person is the risk.** A speaker 10 m from the camera is roughly 100–180 px tall in a 640×360 proxy. That is detectable, but it is the thing that will decide whether Follow works at the back of the stage. See §6 for the measurement that settles it.

Sender timestamps are **not** usable for latency compensation: the ProPresenter Mac's NDI timestamps run ~0.9 s ahead of this PC's clock, while frame-to-frame jitter is only ~3 ms. NDI's own docs recommend NTP for cross-machine timestamps. Use the local arrival time (`Stopwatch` at `capture_v3` return) as the clock for prediction.

### Licence

Redistribution is allowed: SDK binary files may ship *inside your application folder* if the app's EULA covers the NDI SDK terms; include `Processing.NDI.Lib.Licenses.txt` next to the DLL, link to ndi.video wherever NDI is selected and in the docs, and carry the "NDI® is a registered trademark of Vizrt NDI AB" line. Do not install the DLL into the system path, do not ship the NDI Tools, and note that H.264/H.265 licensing is the application's responsibility. (`Processing.NDI.Lib.Licenses.txt` is in the runtime folder and must be copied into the build output — the spike does this.)

---

## 2. Pose estimation

### Runtime

| Runtime | Verdict | Why |
| --- | --- | --- |
| **ONNX Runtime 1.24.4 + DirectML EP** | **Primary** | Measured working on this exact GPU, self-contained NuGet, no OS coupling, one-line CPU fallback. |
| ONNX Runtime CPU EP | **Fallback** | Same package, 11 ms/pose, still fast enough at 10–15 Hz; survives a broken GPU driver. |
| Windows ML (`Microsoft.Windows.AI.MachineLearning` 2.x) | **Deferred, not rejected** | The forward path (DirectML is explicitly "sustained engineering"; the DirectML repo says maintenance mode), but hardware EPs are downloaded per machine through the Windows ML catalog and require Windows 11 24H2+, i.e. internet + Windows servicing at install time. Not needed at 1.5 ms. Switching later is a provider-registration change, not a rewrite. |
| TensorRT / TensorRT-RTX | **Reject** | Blackwell needs TensorRT ≥ 10.8 (release notes); adds CUDA + TRT DLLs (~GB), engine builds tied to GPU/driver, and a C++ interop layer — for a model that already runs in 1.5 ms. |

The Blackwell question the ticket flagged is answered by measurement, not by hope: `nvidia-smi` reports `compute_cap 12.0`, and DirectML does not care — it is a D3D12 compute API, so sm_120 is the driver's problem, not the EP's. ONNX Runtime 1.24.4 loaded `DmlExecutionProvider`, compiled the graph, and ran both models for hundreds of iterations at 1.3–1.5 ms. For the record, TensorRT 10.8+ does support the 50-series, and Windows ML's `NvTensorRtRtx` EP requires RTX 30XX+ — but neither is needed here.

DirectML costs ~1.8 s to compile the pose session on first load (0.7 s for the detector). Pre-warm the sessions at app start, during the splash, or the first Follow engagement will visibly stall.

### Models

| Model | Licence | Verdict |
| --- | --- | --- |
| **RTMPose-M** (mmpose) | Apache-2.0 | **Primary.** COCO-17 keypoints, SimCC head, ONNX exports cleanly, 1.5 ms. |
| RTMO-s (mmpose) | Apache-2.0 | Fallback single-stage multi-person pose if we want to delete the detector; weaker on small persons at proxy resolution. |
| **YOLOX-nano** (detector) | Apache-2.0 | **Primary.** Measured here; simplest decode of the lot (one `[1,3549,85]` tensor, no anchors), so easiest to keep correct in C#. |
| RTMDet-nano (detector) | Apache-2.0 | Upgrade path if YOLOX-nano misses people at the back of the stage: better small-object recall, ~2–3 ms at 640. |
| YOLOv8-pose / YOLO11-pose (Ultralytics) | **AGPL-3.0** | **Disqualified.** Shipping it in a closed-source desktop app obliges us to publish the app's source (or buy a commercial licence). This is the single biggest licensing trap in this space. |
| MoveNet | Apache-2.0 | Viable but TensorFlow/TFLite-first; a converted ONNX is a second-hand artefact with weaker keypoint quality for a cropped person. |
| MediaPipe / BlazePose | Apache-2.0 | Reject for C#: the shipped artefact is `.tflite`; a .NET TFLite runtime is another native dependency and a worse-maintained path than ORT. |

### Measured throughput (RTX 5060, DirectML vs CPU)

| Model | Input | DirectML p50 / p95 | CPU p50 / p95 |
| --- | --- | --- | --- |
| RTMPose-M | 1×3×256×192 | **1.47 / 1.68 ms** (681/s) | 11.02 / 14.00 ms (91/s) |
| YOLOX-nano | 1×3×416×416 | **1.26 / 1.41 ms** (795/s) | 6.66 / 7.31 ms (150/s) |

Four cameras running concurrently (four sessions, one thread each, measured over 4 s):

| | Aggregate | Per camera | p95 latency |
| --- | --- | --- | --- |
| RTMPose-M, DirectML | 728 inferences/s | 182/s | 5.9 ms |
| RTMPose-M, CPU | 221 inferences/s | 55/s | 20.6 ms |
| YOLOX-nano, DirectML | 998 inferences/s | 250/s | 4.2 ms |

Four cameras at 30 fps need 120 inferences/s of each model. DirectML gives 6–8× headroom; even the CPU fallback covers it.

### Whole frame, end to end (the number that matters)

Simulated 640×360 proxy frame → copy out of the NDI buffer (0.05 ms) → detector preprocess (0.92 ms) → detector (1.71 ms) → crop → pose preprocess → pose (2.39 ms) → SimCC argmax → keypoints:

**5.0 ms p50, 5.7 ms p95, 7.0 ms max per camera per frame** — 201 frames/s on a single stream.

At 15 Hz × 4 cameras that is 300 ms of GPU queue per second (~30 %); at 30 Hz × 4 it is 60 %. Either fits; 15 Hz is the recommendation because the camera cannot use more. Re-exporting the detector at 640×640 input adds roughly 1.5 ms (2.4× the pixels), still well inside budget.

---

## 3. Person identity

The reference app used Apple feature prints. On Windows the three candidate mechanisms are not alternatives so much as layers, and the cheap layers do most of the work.

**Recommendation, in order:**

1. **Motion gate first (free).** Constant-velocity Kalman per track, Hungarian assignment on IoU plus centre distance. Two people walking past each other at different speeds are separated by this alone in the common case.
2. **Appearance embedding only when the motion gate is ambiguous.** Crop the torso (upper ~60 % of the box), resize to 128×256, run **OSNet-x0.25** (512-d), cosine distance against a per-track EMA gallery. Trigger it only when two boxes are within ~1.5 box-heights, because that is the only time it is needed — which also makes its cost irrelevant. Assignment score = 0.7 × appearance + 0.3 × motion.
3. **Degraded fallback if the embedding cannot ship:** 3×4 spatial HSV histogram of the torso + Bhattacharyya distance. Cheap and dependency-free, but it cannot separate two people dressed alike; in that case rely on inertia ("never switch identity on one ambiguous frame; require two consecutive confident observations").

Why not a tracker as the primary mechanism: ByteTrack (MIT) and BoT-SORT (MIT) both give you (1) and the plumbing around it, but ByteTrack is purely positional and BoT-SORT's ReID variant still needs an embedding model. Implementing the ~150 lines of Kalman+Hungarian ourselves is preferable to taking a research repo we cannot debug in C#.

Failure modes to design for, honestly:

- **Identical uniforms / choir robes at 640×360.** The torso crop is ~60×90 px; upsampled, the embedding has little to work with. Expect the motion gate to carry these cases, and expect occasional swaps during a genuine cross.
- **Occlusion by furniture/pulpit** — the track must coast (predict) for up to ~1 s rather than drop identity.
- **Someone entering frame near the target** — never adopt a new identity when the current track is lost; re-acquire explicitly, and let the framing hold still rather than jump.
- **Model licence:** torchreid (OSNet) is MIT, but the published weights are trained on Market-1501/MSMT17, whose dataset terms are research-only. If that matters — flag it, don't hand-wave it — fine-tune/validate on recorded church footage, or ship tier 3 only for v1.

Cost: one 128×256 embedding per ambiguous crossing, i.e. a few per service. Same order as the pose model (~1–2 ms); measure it once the ONNX export exists (this machine has no Python, so export happens on a dev machine and the artefact is checked in).

---

## 4. Latency budget

| Stage | Number | Source |
| --- | --- | --- |
| Camera sensor → NDI\|HX3 preview decoded in our app | **~100 ms** (certified ceiling; GOP 20, keyframe < 80 ms) | NDI certification technical requirements / NDI HX3 docs |
| Frame delivery jitter on this LAN | +0.5–3 ms (p95 36.6 ms capture-call vs 33.4 ms p50 cadence) | measured |
| Copy + preprocess + detect + pose + decode | **5.0 ms p50 / 5.7 ms p95** | measured |
| Tracker + framing arithmetic | < 0.2 ms | estimate |
| VISCA-IP command over UDP 52381 | < 1 ms on 1 GbE | LAN |
| Camera accepts command and starts moving | ~1 frame (~33 ms) | vendor behaviour, to be measured |
| Camera actually moves | **dominant**: pan 1.7–80 °/s, tilt 1.7–60 °/s, so a 10° correction at 30 °/s is 330 ms | BirdDog X4 Ultra tech specs |

So: **~110 ms photons → VISCA command; 150–250 ms before the picture has visibly moved; several hundred ms to settle a large correction.**

> **The ~110 ms is a budget estimate, not a measurement.** Only the 5.0 ms inference figure and the
> LAN timings in that table were measured; the NDI glass-to-glass number is a certification ceiling
> and the servo delay is vendor behaviour nobody has timed here. Anything downstream — including the
> framing controller's default prediction horizon — must label it as an estimate until ticket #7
> captures the real command-to-motion.

What that means for the loop:

- Out of a 100–200 ms budget, NDI eats essentially all of it. There is no version of Follow that reacts to where the speaker *was*; it must compute the error against a **predicted position ~150 ms ahead** (constant-velocity extrapolation, clamped, with the dead zone applied to the predicted position).
- A speaker walks 1.2–1.5 m/s. At 10 m and 60° HFOV that is ~8 °/s of pan; at 5 m, ~16 °/s. Over the 110 ms delay the target moves 0.9–1.8°, which is exactly the size of a sensible dead zone — which is why prediction, not a smaller dead zone, is the answer.
- **Minimum useful rate: 10 Hz of framing output.** At 10 Hz the target advances 0.8° per update at 10 m; at 5 Hz it is 1.6° and starts to look steppy at tele. **Perception at 15 Hz** (pose every second frame at 30 fps, detector every third) is the sweet spot; 30 Hz buys nothing because the camera's mechanics low-pass everything above a few Hz, and the ~100 ms transport delay dominates regardless.
- Command **velocity**, not absolute position, between corrections. A camera asked for a position jump of 2° with the X4's mechanics visibly overshoots; the macOS app's easing/dead-zone constants will need re-tuning for these units anyway (ADR 0003 already says the pan/tilt calibration is per Camera).

---

## 5. Licensing and redistribution

| Component | Licence | Ship? |
| --- | --- | --- |
| NDI runtime `Processing.NDI.Lib.x64.dll` (+ `.Licenses.txt`) | Proprietary, royalty-free, with attribution/link/trademark duties | Yes, inside the app folder only |
| ONNX Runtime 1.24.4 (`Microsoft.ML.OnnxRuntime.DirectML`) | MIT | Yes |
| DirectML 1.15.4 (`Microsoft.AI.DirectML`) | MIT | Yes (18 MB) |
| SkiaSharp (already implied by Avalonia) | MIT | Yes |
| RTMPose / RTMO / RTMDet (mmpose, mmdet) | Apache-2.0 | Yes; COCO/AIC training-data provenance is the usual caveat |
| YOLOX | Apache-2.0 | Yes |
| OSNet / torchreid | MIT (code); weights trained on research-only datasets | Yes, with a licence note — or retrain |
| ByteTrack / BoT-SORT | MIT | Yes, if used |
| **Ultralytics YOLOv8/YOLO11 pose** | **AGPL-3.0** | **No** — incompatible with a closed-source desktop app without a commercial licence |
| NDI Tools | Proprietary | **No** — link to ndi.video/tools instead |
| H.264/H.265 codecs | Patent pools | Not our problem for *receiving* NDI\|HX (the NDI runtime decodes); flagged by NDI as the app's responsibility if we ever encode |

---

## 6. What is still unmeasured, and how to measure it

The cameras were off during this research (no BirdDog sources on the network; the only senders were three ProPresenter feeds on the Mac mini). These four measurements decide the remaining tuning, and each is a 10-minute job once a camera is powered:

1. **Per-camera proxy geometry.** Point `spike/NdiProbe` at a camera with `bandwidth=lowest` and again with `highest`. Record `xres/yres/FourCC/fps` and whether the proxy is 640×360 as the HX3 table claims, at each camera video format (1080p30/1080p60). The probe prints all of it.
2. **HX3 glass-to-glass on this LAN.** Point the camera at a running stopwatch (or NDI Test Patterns with a timecode), capture the preview and a screen photo of the same instant; repeat 10 times. Expect 80–100 ms; if a camera is configured with a long GOP or a B-frame delay, it will be worse and the camera settings need changing (NDI's own docs warn that most HX encoders are not low-latency out of the box).
3. **VISCA-IP command-to-motion.** Send a 2° relative pan, timestamp it, and capture the preview to see the first frame where the image moves. This closes the gap between "we commanded" and "the camera moved", and it is what the framing controller's prediction horizon should be tuned against.
4. **Pose accuracy at 640×360.** Record 60 s of a speaker at the far end of the stage at proxy resolution and at full 1080p. Run both through `spike/PoseBench`-style decode and compare keypoint positions in angle space. If the proxy's keypoints jitter more than ~0.3°, escalate the *followed* camera to `bandwidth=highest` (measured cost: 6.7 % of one core, 242 MiB/s of buffer traffic) and keep proxies for the other three.

---

## Sources

- NDI SDK licensing and distribution: <https://docs.ndi.video/all/developing-with-ndi/sdk/licensing>, <https://docs.ndi.video/all/developing-with-ndi/sdk/software-distribution>
- NDI receiver parameters, bandwidth modes: <https://docs.ndi.video/all/developing-with-ndi/sdk/ndi-recv>
- NDI proxy stream: <https://docs.ndi.video/all/getting-started/white-paper/bandwidth/ndi-proxy-and-bandwidth-optimization>
- NDI HX3 bitrates and proxy resolution: <https://docs.ndi.video/all/getting-started/white-paper/bandwidth/ndi-hx3-h.264-8bit-4-2-0>
- NDI HX3 certification latency (100 ms glass-to-glass, GOP 20, keyframe < 80 ms): <https://docs.ndi.video/all/developing-with-ndi/ndi-certified/certification-guidelines/technical-requirements>
- NDI video frame fields (xres/yres/FourCC/stride/timestamp): <https://docs.ndi.video/all/developing-with-ndi/sdk/frame-types>
- ONNX Runtime Windows guidance and DirectML status: <https://onnxruntime.ai/docs/get-started/with-windows.html>, <https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html>
- Windows ML execution providers: <https://learn.microsoft.com/en-us/windows/ai/new-windows-ml/supported-execution-providers>
- TensorRT 10.8 Blackwell support: <https://docs.nvidia.com/deeplearning/tensorrt/10.x.x/getting-started/release-notes-10/10.8.0.html>
- BirdDog X4 Ultra specs (20× zoom, 60°–3.5° HFOV, pan 1.7–80 °/s): <https://birddog.tv/x4-techspecs>
- Model licences: <https://github.com/open-mmlab/mmpose> (Apache-2.0), <https://github.com/KaiyangZhou/deep-person-reid> (MIT), <https://github.com/ifzhang/ByteTrack> (MIT), <https://github.com/NirAharon/BoT-SORT> (MIT), <https://github.com/ultralytics/ultralytics> (AGPL-3.0)
