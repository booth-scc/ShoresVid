# Framing controller at tele — offline prototype

Prototype for ticket [#4](https://github.com/booth-scc/ShoresVid/issues/4), built 2026-12-09.
It answers the part of the question that can be answered without a camera: **does the ported
controller have the right shape, and is there a tuning surface to judge the numbers on?**
The judgement itself — whether it reads as smooth on a BirdDog at tele — is field work and has
not been done. The cameras were offline and no rehearsal was available.

Nothing in this prototype captures, encodes or receives video. The picture is synthetic and says so on
screen. No NDI frame was captured. The VISCA bytes are printed, and a guarded drive path can hand them
to a sink, but no datagram in this repository has been sent to a camera.

## What is in the box

```
prototypes/framing-controller/
  ShoresVid.FramingController/          pure class library, no Avalonia, no NDI
  ShoresVid.FramingController.Tests/    xunit tests at the seams listed below
  ShoresVid.FramingController.Overlay/  runnable Avalonia window, synthetic picture only
  calibration/cameras.example.json      the shared calibration shape, with placeholder values
  .gitignore                            ignores a calibration file written inside this directory,
                                        not the committed repo-root calibration/cameras.json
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

# drive mode: refused today, because no camera in the file is measured
dotnet run --project ShoresVid.FramingController.Overlay -- --drive
```

The overlay starts in the waist shot with the speaker standing at centre, then loops a
20-second scripted walk: stand, walk right, stand, walk left across the camera, stand, walk
back. The standing phases carry a ±0.12° sway so "a standing speaker must not move the shot"
is something you can watch. Pause stops the scenario and the controller together; Reset
re-establishes the shot at the current rule. Pause, Reset and closing the window also send the
pan/tilt stop, because pausing or closing abandons a velocity command mid-move.

## The controller, in one screen

`FramingController.Step(observation, timestamp)` is the whole loop; it is stateful per Camera
and is meant to be called at 10 Hz, matching the VISCA cadence in
[`docs/research/follow-perception.md`](../research/follow-perception.md).

- **Pixel to angle** runs on the 640×360 preview grid with the rectilinear projection from
  [`docs/research/birddog-x4-visca.md`](../research/birddog-x4-visca.md) §4.3:
  `f_px = (W/2)/tan(hfov/2)` and `angle = atan((x − W/2) / f_px)`. At the reference 58° wide lens
  `f_px ≈ 1039`; at tele it is ≈ 17 200.
- **Why this departs from the linear factor.** `follow-perception.md` §1 says a degree costs
  `HFOV / 640` pixels — 0.094°/px at 60° wide. That is the frame's **average** gain. The
  rectilinear gain is about 10 % larger at frame centre (0.103°/px) and about 17 % smaller at the
  edge (0.078°/px), and a person is not always at the centre. The controller therefore converts
  each error through `atan` at the framing point and uses the local derivative for the speaker's
  frame velocity. At 60° wide the two mappings disagree by over a degree 160 px off centre.
  The synthetic scene and the closed-loop tests project through the *same* `PreviewGeometry`
  (`PixelsFromCentre` is the inverse of `DegreesFromCentre`), so the loop is testing one mapping,
  not two.
- **Dead zone** is a box around where the rule wants the person (the "framing point"). Only the
  part of the error *outside* the box is corrected. That is what makes the approach decelerate
  into the box instead of stopping dead at its edge, and it means a target inside the box emits
  exactly zero pan/tilt rate.
- **Target prediction** is a least-squares constant-velocity fit over 500 ms of observations,
  extrapolated by a horizon **composed of two terms**: the preview (glass-to-frame) latency budget
  plus the camera's own command-to-motion. The preview term is **100 ms, a budget estimate, not a
  measurement** (the NDI|HX3 glass-to-glass ceiling); the command term is
  `latencyMs.commandToMotion` when the calibration file has an optically measured value, and is
  simply absent when it does not — the two are never substituted for one another. An operator
  dragging the slider replaces the whole horizon and the label says so. The panel prints the
  horizon actually in use and where each term came from.
- **Lead room** is signed toward travel and is computed from the speaker's velocity **in the
  room**, not in the frame: room velocity = frame velocity + the camera's own pan rate. Without
  that correction the lead vanishes exactly when the follow is working (the person is stationary
  in frame), and reverses when the camera pans past them. The direction engages after three
  consecutive agreeing ticks so ±2 px pose jitter cannot flicker it.
- **Rate limiting** is a proportional easing gain plus an acceleration limit (12°/s² default),
  clamped by the camera's mechanical speed at the current zoom. A walking speaker therefore
  produces a ramp, not a step, and the camera stops pushing when it reaches a travel limit.
- **Shot size** drives zoom through the calibrated HFOV table: the HFOV that renders the
  observed person at the wanted fraction of frame height, turned into a lens position by
  `ZoomCalibration.PositionForHfov`. That inverse needs `zoom.wideEnd`, because which end of
  0..max is wide is OUTSTANDING (research §4.2); with it unknown the controller refuses to compute
  a position rather than assume position 0 is wide.
- **Lost** (no observation) holds pan/tilt/zoom exactly, forgets the velocity estimate so
  reacquisition cannot cause a jump, and sends the explicit pan/tilt stop — the GLOSSARY behaviour.
- **A stop is a command.** Every tick carries an explicit pan/tilt **velocity** command. When the
  controller wants no motion it sends the stop form, not "nothing": silence leaves the camera doing
  whatever the last velocity command said. The stop is
  `81 01 06 01 03 03 03 03 FF` — the documented `PTZ Direct` shape with the direction bytes at 03
  (the research note writes the same thing as "stop (`p=q=3`)"); the seven-byte shorthand sometimes
  quoted for it is not a valid Direct packet, so it is not used.
- **Zoom is absolute.** `81 01 04 47 0p0q0r0s FF`, the four-nibble position from research §1.1,
  carrying the eased lens position that follows the HFOV target. There is **no velocity zoom and no
  zoom stop** in this prototype: BirdDog documents no velocity zoom command, and an absolute move
  ends where it was told to. (The earlier `81 01 04 07 2p/3p` guess was invented, and `03` there is
  Sony's *wide*, not a stop — removed.)

Angles are in degrees: pan positive to the right, tilt positive up **in the room**. The trace shows
the pan/tilt velocity datagram and the absolute zoom datagram; nothing is read back from a camera.

## Position space, home and mount orientation

Counts only become angles once the file's space and home are applied:
`degrees = (count − home) / countsPerDegree`, where `home` is the file's measured home count or, when
absent, the space's zero (0 signed, `0x8000` unsigned). Reading unsigned counts as if zero were the
centre makes the whole negative half of the travel unreachable — the controller would clamp at 0° and
never pan left. The setup applies both, and reverses the tilt travel and tilt sign when
`mount.inverted` is set.

An unknown `positionSpace` is treated as not measured: the overlay still draws with the declared zero,
and the drive path refuses the camera.

## Reference defaults — placeholders, not measurements

The controller must run before the BirdDogs are calibrated. These are the numbers it runs on
when `calibration/cameras.json` is absent or a value is null.

**Placeholders are for layout and offline tuning only.** The overlay may draw with them so the
screen looks right; **any path that drives a camera refuses while a drive-relevant field is null**,
names the field, and sends nothing. `CameraCalibration.MissingMeasuredFields` is what that gate reads
(computed from the values *and* from what the loader had to substitute), and `ViscaDrive.TryCreate`
enforces it. This is stated the same way in
[`calibration/schema.md`](../../calibration/schema.md) and
[`docs/calibration/runbook.md`](../calibration/runbook.md).

| Setting | Default | Status |
| --- | --- | --- |
| Pan/tilt counts per degree | 14.4 | Reference-app PTZOptics assumption; **not** a BirdDog measurement |
| Pan travel | ±170° (±2448 counts) | X4 mechanical range from the vendor spec, counts computed at 14.4/° |
| Tilt travel | −30…+90° (−432…1296 counts) | X4 mechanical range, counts computed at 14.4/° |
| HFOV wide / tele | 58° / 3.18° | 20× focal ratio applied to 58°; the real curve is unpublished |
| Zoom positions | 0 wide … 16384 tele | 0x4000 is the vendor's exact zoom maximum; the direction is a placeholder |
| Pan speed wide / tele | 60 / 6 °/s | Placeholder; SpeedByZoom is On by default and has no VISCA control |
| Tilt speed wide / tele | 40 / 4 °/s | Placeholder for the same reason |
| Command-to-motion latency | none | The 100 ms preview budget is an estimate; the camera term is unmeasured |
| Eye line | 34% from top | Starting composition for a waist shot |
| Shot size | 72% of frame height | "Waist"; the overlay labels full/waist/close |
| Lead room | 8% of width | Starting value; must be judged |
| Dead-zone width / height | 14% / 20% (90 × 72 px) | Starting value; must be judged |
| Easing rate | 3 /s | Proportional gain; the visible feel knob |
| Acceleration limit | 12 °/s² | Controller mechanic, not a framing rule |
| Prediction horizon | 100 ms + measured command delay | Preview budget **estimate**; slider 0–300 ms overrides |

The example JSON under the prototype documents the shape with every contract field null — it is not
drivable and carries no camera address — with illustrative numbers in a non-contract `_exampleValues`
block and the 100 ms preview budget in `_previewLatencyBudget`. The shared repo file carries nulls and
the vendor's `referenceDefaults`; loading it makes the header say the camera is uncalibrated and that
placeholders are in use.

## The calibration contract (shared with the calibration ticket)

The shared file exists: `calibration/cameras.json`, written by
[`tools/ShoresVid.Calibration`](../../tools/ShoresVid.Calibration/) and specified in
[`calibration/schema.md`](../../calibration/schema.md). **Every measured field in it is currently
null** — no powered run has completed — so the prototype still runs entirely on the placeholder
numbers above. That is visible in the header, not hidden.

The two tickets pull in slightly different directions, and both are right: ticket #7's schema
says a null means *not measured* and a real Follow must treat an uncalibrated camera as unusable;
ticket #4 needs a running controller before calibration exists. The prototype therefore loads the
file, merges nulls **per field** with the labelled PTZOptics placeholders, records which fields it had
to substitute (`FallbackFields`), and exposes `UsesReferenceDefaults` and `MissingMeasuredFields` so a
drive path can refuse an uncalibrated camera while the prototype stays tunable. The overlay skips a
camera marked `"fixed": true` (the Maki).

The file is read by two hand-maintained DTOs — the tool's `CalibrationModels.cs` and this
prototype's `CalibrationSet.cs`. That duplication is deliberate for throwaway code and both must be
changed together; a test parses the committed file through both and fails if the key sets drift.

Discovery walks up from the executable, so running the overlay from the prototype directory finds
the repo-root file; `--calibration=<path>` overrides it:

```json
{
  "cameras": [{
    "id": "cam-1", "model": "BirdDog X4 Ultra", "ip": "192.168.10.183",
    "fixed": false, "status": "uncalibrated",
    "mount": { "position": "back left", "inverted": false, "positionSpace": "signed",
               "homePanCounts": 0, "homeTiltCounts": 0 },
    "pan":   { "countsPerDegree": 192.75, "minCounts": -32767, "maxCounts": 32767 },
    "tilt":  { "countsPerDegree": 160, "minCounts": -4800, "maxCounts": 14400 },
    "zoom":  { "maxPosition": 16384, "homePosition": 0, "wideEnd": "low",
               "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ] },
    "speed": { "panDegPerSecondWide": 80, "panDegPerSecondTele": 1.7,
               "tiltDegPerSecondWide": 60, "tiltDegPerSecondTele": 1.7 },
    "latencyMs": { "commandToMotion": null, "positionPollLowerBoundMs": 24,
                   "absolutePositionAccuracyCounts": 2 }
  }]
}
```

The values in that snippet are illustrative; do not treat them as measured. `commandToMotion` is
null because the tool cannot measure it: position polling only produces the labelled lower bound,
and the optical figure is typed in by hand. Extra keys — the provenance fields in `schema.md`,
`referenceDefaults`, `status`, `fixed` — are ignored or carried through; the contract keys are the
ones the loader needs. Null (or missing) values fall back per field and the camera is flagged
`UsesReferenceDefaults`. A malformed file throws rather than silently producing placeholders — a
calibration that cannot be read should be obvious.

## Drive mode — real, guarded, untested against hardware

`Drive/ViscaDrive.cs` encodes the controller's two commands per tick into VISCA-over-IP datagrams
(8-byte header, sequence number, payload) and hands them to an `IViscaSink`:

- `RecordingViscaSink` is the default. It records and prints; it opens no socket.
- `UdpViscaSink` sends to the camera's port 52381. It is constructed **only after every check
  passes**, so a refused `--drive` never opens a socket; the header then shows why, over the
  synthetic picture.

It refuses to exist — printing why, and sending nothing — unless **all** of these hold:

1. `--drive` was passed explicitly;
2. `calibration/cameras.json` was found;
3. the camera is in that file and is not `fixed`;
4. every drive-relevant field is present (`CameraCalibration.CanDrive`) — counts/degree, travel,
   position space, home, zoom table, observed `wideEnd`, the four speeds — and the refusal lists
   the missing ones;
5. the file has an IP address for it.

What it sends is the pan/tilt velocity command and the absolute zoom command, plus the pan/tilt stop
on pause, reset, and window close. Nothing is read back: there is no position loop, no completion
check and no confirmation that the camera obeyed. That is the next piece of work, and it needs a
camera. Today every measured field is null, so `--drive` is refused and only the recording sink can
run. Unit tests cover each refusal and the emitted bytes through the recording sink; **no test opens
a socket, and no datagram has been sent to a camera.**

## The picture seam — and what has not happened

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
the scene and the stand-in detector. It projects through `PreviewGeometry`, the same mapping the
controller uses.

**No NDI frame has been captured, received or rendered by this prototype.** The next step is to
wire `spike/NdiProbe`'s P/Invoke façade into an `NdiPictureSource` behind this interface: ask for
`bandwidth=lowest` and `BGRX_BGRA`, copy pixels out of the capture buffer before
`NDIlib_recv_free_video_v2`, and stamp the local arrival time from a `Stopwatch`. That work needs
the cameras on the network and a licence-compliant NDI runtime; it is not faked here.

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

Then, once a camera and an NDI source are wired, repeat 1–4 against a live picture, then in drive
mode on a waist-up shot at tele. The trace numbers that matter are: the rate at which the camera
actually moves for a walking speaker, the settle time after a reversal, and any visible correction
inside the dead zone.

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
| Prediction horizon | 100 ms + measured delay | | |
| Pan/tilt counts per degree | 14.4 | | from the calibration run, not a slider |
| HFOV wide/tele and zoom curve | 58° / 3.18° | | from the calibration run |
| Pan/tilt speed curves | 60/6, 40/4 °/s | | from the calibration run |
| Command-to-motion latency | — | | optical method only (LED + 240 fps phone) |
| Visible lag at 10 m | — | | seconds or degrees, estimated against a person walking |
| Overshoot at a reversal | — | | visible / not visible, and how far |
| Settle time after a 2° correction | — | | from the trace: rate returns to zero |

Also record what the camera did, not only what the controller asked: a camera that trails the
command makes a good controller look bad, and that is exactly the distinction the trace exists
to expose.

## What is verified vs pending

**Verified offline**

- Tests pass and `dotnet build` is warning-free.
- Inside the dead zone: zero pan/tilt rate, and the explicit stop bytes rather than silence.
- Narrowing the dead zone at runtime changes the command without resetting the pose.
- Walking target: no per-tick rate step larger than the acceleration limit; the rate settles at
  the speaker's angular speed; the pan pose never reverses, with the world projected through the
  same atan mapping.
- Lead room sign is toward travel, survives a camera that is keeping up, and ignores standing
  sway/jitter.
- Prediction extrapolates by the composed horizon: 100 ms preview budget, plus the measured
  command-to-motion when the file has one, or the operator's override.
- An inverted mount flips the tilt direction on the wire and reverses the tilt travel limits.
- Unsigned counts with a non-zero home produce a range centred on the home, and the camera can pan
  left from 0°.
- Pan/tilt clamp exactly at travel limits and stop pushing; the initial pose clamps into zoom range.
- Lost holds pose/zoom exactly, sends the stop, and does not creep.
- Shot size zooms until the person is within 1 px of the wanted height and does not move when
  already correct.
- The rectilinear mapping is exercised at wide and tele, including a mid-frame point that the
  linear factor gets wrong, and `PixelsFromCentre` round-trips through `DegreesFromCentre`.
- The calibration file parses field-for-field, nulls fall back per field, discovery walks up the
  tree, and the two DTO copies agree on the committed file.
- The drive path refuses without `--drive`, without a file, for a fixed source, an unknown position
  space, or any drive field that is neither measured nor a declared estimate (ADR 0005); a refusal
  never constructs a socket; when it does run against a recording sink it emits the documented
  datagrams, stop included, and the pause/reset/close path sends the stop.
- The overlay launches and runs; the trace at 10 Hz shows the live commands.

**Pending — not verified by this prototype**

- By this prototype itself: no real camera driven, no NDI receive, no VISCA send — no capture, no
  packet, no video, no NDI frame. The calibration tool, not this prototype, is what talks to the
  Cameras.
- The measured table is partial. Position space, homes, end stops and 14.4 counts/degree on both axes
  were measured on 2026-12-10, and Follow runs on ADR 0005's declared HFOV curve; measured speed at
  code 10 arrived on 2026-12-13 (11.8–14.5 °/s pan, 10.4–12.6 °/s tilt). HFOV at any zoom, the zoom
  direction (`0x0000` is assumed wide), the rest of the speed-code mapping, SpeedByZoom behaviour,
  command-to-motion latency and mount orientation remain unmeasured; ticket #7 owns them.
- Whether the move *feels* smooth, whether a walking speaker is followed without visible
  correction, and whether a hand-steered zoom holds shot size. These are judgements, not tests.
- Real pose jitter and real detection dropouts: `SyntheticPictureSource.Observe()` is ground
  truth with optional ±2 px noise; perception is ticket #3's stack, not wired here.
- Drive mode against hardware: this prototype has never sent a datagram through a UDP sink and no
  stop has been observed on a camera from it. The safety model (stop on quit, stop when Next changes,
  stop when the hand leaves the control) is not implemented here; the stop on pause/reset/close is.
- Nothing verifies that the camera obeys the absolute zoom; the position scale comes from the tool's
  measurement, not from anything this prototype has observed.

## Test seams

Each test is written at a public boundary and named for the behaviour, not the implementation:

| Seam | Tests catch | Tests miss |
| --- | --- | --- |
| `PreviewGeometry` | rectilinear px↔angle both ways at wide and tele, the departure from the linear factor | lens distortion, real HFOV curve |
| `CalibrationSet` / `ZoomCalibration` | file contract, null fallback, discovery, interpolation, wide-end direction, drive readiness on measured or declared values | that a declared estimate matches the lens |
| `CameraSetup` | position space and home applied to counts, tilt inversion, travel limits | real encoder linearity |
| `FramingController.Step` | dead zone, ramp, lead sign, prediction composition, limits, lost, explicit stops, mount inversion | how it feels, real latency |
| `ViscaVelocityCommand` / `ViscaZoomCommand` | pan/tilt bytes and the stop; the absolute zoom nibbles | whether the camera accepts/obeys them |
| `ViscaDrive` | every refusal, the emitted datagrams, the stop on abandon | anything on a wire |

The controller tests drive it in closed loop (the picture position depends on the camera pose, through
`PreviewGeometry`), so a controller that "follows" by jumping to the target cannot pass the
rate-continuity checks.
