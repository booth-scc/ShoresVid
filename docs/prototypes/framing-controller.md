# Framing controller at tele — offline prototype

Prototype for ticket [#4](https://github.com/booth-scc/ShoresVid/issues/4), built 2026-12-09.
It answers the part of the question that can be answered without a camera: **does the ported
controller have the right shape, and is there a tuning surface to judge the numbers on?**
The judgement itself — whether it reads as smooth on a BirdDog at tele — is field work and has
not been done. The cameras were offline and no rehearsal was available.

Nothing in this prototype captures, encodes or sends video. The picture is synthetic and says
so on screen; the VISCA command is printed, not transmitted.

## What is in the box

```
prototypes/framing-controller/
  ShoresVid.FramingController/          pure class library, no Avalonia, no NDI
  ShoresVid.FramingController.Tests/    30 xunit tests at the seams listed below
  ShoresVid.FramingController.Overlay/  runnable Avalonia window, synthetic picture only
  calibration/cameras.example.json      the shared calibration shape, with placeholder values
  .gitignore                            keeps a real calibration/cameras.json out of git
```

### Run it

Needs the .NET 10 SDK (10.0.404 on the livestream PC) and Windows. Avalonia 12.1.6 comes from
NuGet; nothing else is required.

```powershell
cd prototypes/framing-controller
dotnet build
dotnet test
dotnet run --project ShoresVid.FramingController.Overlay

# the overlay discovers the repo-root calibration/cameras.json by walking up;
# pass a path to override
dotnet run --project ShoresVid.FramingController.Overlay -- --calibration=calibration/cameras.json
```

The overlay starts in the waist shot with the speaker standing at centre, then loops a
20-second scripted walk: stand, walk right, stand, walk left across the camera, stand, walk
back. The standing phases carry a ±0.12° sway so "a standing speaker must not move the shot"
is something you can watch. Pause stops the scenario and the controller together; Reset
re-establishes the shot at the current rule.

## The controller, in one screen

`FramingController.Step(observation, timestamp)` is the whole loop; it is stateful per Camera
and is meant to be called at 10 Hz, matching the VISCA cadence in
[`docs/research/follow-perception.md`](../research/follow-perception.md).

- **Pixel to angle** runs on the 640×360 preview grid, not the sensor: a degree costs
  `HFOV / 640` pixels. At the reference 58° wide lens that is **0.09375°/px**; at 3.175° tele it
  is 0.00547°/px — the same numbers the research notes derived.
- **Dead zone** is a box around where the rule wants the person (the "framing point"). Only the
  part of the error *outside* the box is corrected. That is what makes the approach decelerate
  into the box instead of stopping dead at its edge, and it means a target inside the box emits
  exactly zero pan/tilt rate.
- **Target prediction** is a least-squares constant-velocity fit over 500 ms of observations,
  extrapolated by the configured horizon. The default is **110 ms**, the measured
  photons-to-command figure; the overlay exposes it as a slider because the camera's
  command-to-motion is still unmeasured and may be the better horizon on a real unit.
- **Lead room** is signed toward travel and is computed from the speaker's velocity **in the
  room**, not in the frame: room velocity = frame velocity + the camera's own pan rate. Without
  that correction the lead vanishes exactly when the follow is working (the person is stationary
  in frame), and reverses when the camera pans past them. The direction engages after three
  consecutive agreeing ticks so ±2 px pose jitter cannot flicker it.
- **Rate limiting** is a proportional easing gain plus an acceleration limit (12°/s² default),
  clamped by the camera's mechanical speed at the current zoom. A walking speaker therefore
  produces a ramp, not a step, and the camera stops pushing when it reaches a travel limit.
- **Shot size** drives zoom through the calibrated HFOV table: the HFOV that renders the
  observed person at the wanted fraction of frame height. Zoom eases with the same proportional
  gain but is not subject to the degree acceleration limit.
- **Lost** (no observation) holds pan/tilt/zoom exactly, emits no command, and forgets the
  velocity estimate so reacquisition cannot cause a jump — the GLOSSARY behaviour.

Angles are in degrees: pan positive to the right, tilt positive up. The visible command is the
VELOCITY command `81 01 06 01 VV WW 0p 0q FF`; the absolute pan/tilt/zoom on each trace line is
what drive mode would read back and compare against.

## Reference defaults — placeholders, not measurements

The controller must run before the BirdDogs are calibrated. These are the numbers it runs on
when `calibration/cameras.json` is absent or a value is null. Only the 110 ms latency is a
measured figure on this PC; everything else is inherited from the reference app's PTZOptics
assumptions or is a plausible mechanical value.

| Setting | Default | Status |
| --- | --- | --- |
| Pan/tilt counts per degree | 14.4 | Reference-app PTZOptics assumption; **not** a BirdDog measurement |
| Pan travel | ±170° (±2448 counts) | X4 mechanical range from the vendor spec, counts computed at 14.4/° |
| Tilt travel | −30…+90° (−432…1296 counts) | X4 mechanical range, counts computed at 14.4/° |
| HFOV wide / tele | 58° / 3.18° | 20× focal ratio applied to 58°; the real curve is unpublished |
| Zoom positions | 0 wide … 16384 tele | 0x4000 is the vendor's exact zoom maximum |
| Pan speed wide / tele | 60 / 6 °/s | Placeholder; SpeedByZoom is On by default and has no VISCA control |
| Tilt speed wide / tele | 40 / 4 °/s | Placeholder for the same reason |
| Command-to-motion latency | 110 ms | Measured photons-to-command; the camera's own delay is unmeasured |
| Eye line | 34% from top | Starting composition for a waist shot |
| Shot size | 72% of frame height | "Waist"; the overlay labels full/waist/close |
| Lead room | 8% of width | Starting value; must be judged |
| Dead-zone width / height | 14% / 20% (90 × 72 px) | Starting value; must be judged |
| Easing rate | 3 /s | Proportional gain; the visible feel knob |
| Acceleration limit | 12 °/s² | Controller mechanic, not a framing rule |
| Prediction horizon | 110 ms | Controller mechanic; slider 0–300 ms |

The example JSON under the prototype carries the same numbers as documentation of the shape.
The shared repo file carries nulls and the vendor's `referenceDefaults`; loading it makes the
header say the camera is uncalibrated and that placeholders are in use.

## The calibration contract (shared with the calibration ticket)

The shared file now exists: `calibration/cameras.json`, written by
[`tools/ShoresVid.Calibration`](../../tools/ShoresVid.Calibration/) and specified in
[`calibration/schema.md`](../../calibration/schema.md). **Every measured field in it is currently
null** — no powered run has completed — so the prototype still runs entirely on the placeholder
numbers above. That is visible in the header, not hidden.

The two tickets pull in slightly different directions, and both are right: ticket #7's schema
says a null means *not measured* and a real Follow must treat an uncalibrated camera as unusable;
ticket #4 needs a running controller before calibration exists. The prototype therefore loads the
file, merges nulls **per field** with the labelled PTZOptics placeholders, and exposes
`UsesReferenceDefaults` so the app can refuse an uncalibrated camera in production while the
prototype stays tunable. The overlay skips a camera marked `"fixed": true` (the Maki).

Discovery walks up from the executable, so running the overlay from the prototype directory finds
the repo-root file; `--calibration=<path>` overrides it:

```json
{
  "cameras": [{
    "id": "cam-1", "model": "BirdDog X4 Ultra", "ip": "192.168.10.183",
    "fixed": false, "status": "uncalibrated",
    "mount": { "position": "back left", "inverted": false, "homePanCounts": 0, "homeTiltCounts": 0 },
    "pan":   { "countsPerDegree": 192.75, "minCounts": -32767, "maxCounts": 32767 },
    "tilt":  { "countsPerDegree": 160, "minCounts": -4800, "maxCounts": 14400 },
    "zoom":  { "maxPosition": 16384, "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ] },
    "speed": { "panDegPerSecondWide": 80, "panDegPerSecondTele": 1.7,
               "tiltDegPerSecondWide": 60, "tiltDegPerSecondTele": 1.7 },
    "latencyMs": { "commandToMotion": 110, "absolutePositionAccuracyCounts": 2 }
  }]
}
```

The values in that snippet are illustrative; do not treat them as measured. Extra keys — the
provenance fields in `schema.md`, `referenceDefaults`, `status`, `fixed` — are ignored or carried
through; the contract keys are the ones the loader needs. Null (or missing) values fall back per
field and the camera is flagged `UsesReferenceDefaults`. A malformed file throws rather than
silently producing placeholders — a calibration that cannot be read should be obvious.

## What to judge at a Thursday rehearsal

The offline overlay can settle the composition questions before anyone touches a camera:

1. **Standing speaker.** Leave it running through a standing phase for a minute. The shot must
   not move at all. If it does, the dead zone is too small or the pose jitter is being read as
   travel.
2. **Walking speaker.** Watch whether the move reads as a correction or as a follow. Judge
   whether the person sits where the lead-room shading says they should; the trace shows the
   actual rates that would be sent.
3. **Direction reversal.** At the scripted turn, watch for overshoot/undershoot. The trace should
   show the rate crossing zero through the acceleration limit, not a sign flip.
4. **Shot size.** Move the shot-size slider and check the zoom settles without hunting. On a real
   camera this is also the question "does a hand-steered zoom hold shot size?" — not answerable
   offline.

Then, once a camera and the NDI source are wired (the seam is described in the next section),
repeat 1–4 against a live picture, then in drive mode on a waist-up shot at tele. The trace
numbers that matter are: the rate at which the camera actually moves for a walking speaker, the
settle time after a reversal, and any visible correction inside the dead zone.

## Numbers to record

Record the value that was actually used, not the default. **Every changed default is part of
the answer**; write old → new and one sentence on why.

| Field | Default | Rehearsal value | Why it changed |
| --- | --- | --- | --- |
| Eye line | 34% | | |
| Shot size | 72% | | |
| Lead room | 8% | | |
| Dead-zone width | 14% (90 px) | | |
| Dead-zone height | 20% (72 px) | | |
| Easing rate | 3 /s | | |
| Prediction horizon | 110 ms | | |
| Pan/tilt counts per degree | 14.4 | | from the calibration run, not a slider |
| HFOV wide/tele and zoom curve | 58° / 3.18° | | from the calibration run |
| Pan/tilt speed curves | 60/6, 40/4 °/s | | from the calibration run |
| Command-to-motion latency | 110 ms | | measured with a stopwatch or capture |
| Visible lag at 10 m | — | | seconds or degrees, estimated against a person walking |
| Overshoot at a reversal | — | | visible / not visible, and how far |
| Settle time after a 2° correction | — | | from the trace: rate returns to zero |

Also record what the camera did, not only what the controller asked: a camera that trails the
command makes a good controller look bad, and that is exactly the distinction the trace exists
to expose.

## What is verified vs pending

**Verified offline**

- 30 tests pass; `dotnet build` is warning-free.
- Inside the dead zone: zero pan/tilt command, including 60 ticks of ±2 px jitter.
- Narrowing the dead zone at runtime changes the command without resetting the pose.
- Walking target: no per-tick rate step larger than the acceleration limit; the rate settles at
  the speaker's angular speed; the pan pose never reverses.
- Lead room sign is toward travel, survives a camera that is keeping up, and ignores standing
  sway/jitter.
- Prediction extrapolates by the configured horizon (110 ms → 336 + 180 × 0.110 px).
- Pan/tilt clamp exactly at travel limits and stop pushing; the initial pose clamps into zoom
  range.
- Lost holds pose/zoom exactly, emits no command, and does not creep.
- Shot size zooms until the person is within 1 px of the wanted height and does not move when
  already correct.
- The calibration file parses field-for-field, nulls fall back per field, discovery walks up the
  tree, and the VISCA velocity bytes encode direction/speed as expected.
- The overlay launches and runs (checked for 12 s, rendered via `PrintWindow`); the trace at
  10 Hz shows the live commands.

**Pending — not verified by this prototype**

- Any real camera, any NDI receive, any VISCA send. No capture, no packet, no video.
- Counts/degree, travel counts, HFOV at any zoom, speed codes in °/s, SpeedByZoom behaviour,
  command-to-motion latency, position read-back accuracy. All are placeholders or the research
  figure; ticket #7 owns the measurements, and the shared `calibration/cameras.json` is still
  all-null because no powered run has completed.
- Whether the move *feels* smooth, whether a walking speaker is followed without visible
  correction, and whether a hand-steered zoom holds shot size. These are judgements, not tests.
- Real pose jitter and real detection dropouts: `SyntheticPictureSource.Observe()` is ground
  truth with optional ±2 px noise; perception is ticket #3's stack, not wired here.
- Drive mode: no socket, no position read-back loop, no safety stop. The trace shows the bytes
  that would be sent.
- The NDI picture source. `Picture/IPictureSource.cs` documents the seam and exactly what an
  `NdiPictureSource` must do (640×360, BGRA, copy out of the buffer before
  `NDIlib_recv_free_video_v2`, arrival time from the local `Stopwatch`); none of that has been
  run against a camera.
- The synthetic lens uses the same HFOV table and geometry as the controller, so it proves the
  loop is self-consistent, not that the numbers match a BirdDog.

## The picture seam

`Picture/IPictureSource.cs` is the only dependency Follow has on a picture:

```csharp
public interface IPictureSource
{
    string Name { get; }
    int Width { get; }
    int Height { get; }
    PreviewFrame? TryGetLatestFrame();   // 640x360 BGRA + local arrival time
}
```

`SyntheticPictureSource` implements it and is labelled "no camera, no NDI" in the header and
inside the frame. It also exposes the ground-truth box and the camera pose, because it is both
the scene and the stand-in detector. A production `NdiPictureSource` would use the P/Invoke
façade from `spike/NdiProbe`, ask for `bandwidth=lowest` and `BGRX_BGRA`, copy pixels out of the
capture buffer, and stamp the local arrival time; the controller needs nothing else.

## Test seams

Each test is written at a public boundary and named for the behaviour, not the implementation:

| Seam | Tests catch | Tests miss |
| --- | --- | --- |
| `PreviewGeometry` | px↔angle scale at wide and tele | lens distortion, real HFOV curve |
| `CalibrationSet` / `ZoomCalibration` | file contract, null fallback, discovery, interpolation | that any number matches a camera |
| `FramingController.Step` | dead zone, ramp, lead sign, prediction, limits, lost | how it feels, real latency |
| `ViscaVelocityCommand` | byte encoding and stop | whether the camera accepts/obeys it |

The controller tests drive it in closed loop (the picture position depends on the camera pose),
so a controller that "follows" by jumping to the target cannot pass the rate-continuity checks.
