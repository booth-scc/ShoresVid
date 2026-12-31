# Calibration file schema — `calibration/cameras.json`

This file is the app's per-camera record of the numbers Follow needs to convert between pixels,
degrees and VISCA counts. It is written by [`tools/ShoresVid.Calibration`](../tools/ShoresVid.Calibration/)
and read by the app. The key names in the **camera contract** below are shared with ticket #4 and
must not be renamed; extra fields are provenance and may be ignored by a consumer.

**A `null` means "not measured".** It never means zero, "the default", or "about right". Follow must
treat an uncalibrated camera as unusable for Follow and say so, rather than silently substituting the
reference defaults. Vendor/documented numbers live under `referenceDefaults` and are labelled as
defaults.

**Three hand-maintained copies.** `tools/ShoresVid.Calibration/Calibration/CalibrationModels.cs`,
`prototypes/framing-controller/ShoresVid.FramingController/Calibration/CalibrationSet.cs` and
`src/ShoresVid.Core/Follow/CalibrationSet.cs` each deserialize this file; the tool/prototype
duplication is deliberate for throwaway prototypes, and those two must be changed together — a test
in each direction parses the committed file. Core's `CalibrationSet` is the production Follow
reader: it never substitutes `referenceDefaults` for Follow, so a `null` stays missing and the
Follow drive gate names every missing field. The loader, drive gate and framing controller are
implemented and tested offline in Core (#30); the operator session loads the calibration file named
by `calibrationFile` at startup and injects the `CalibrationSet` into the camera command service
for guarded travel checks (#31) and into the Follow runtime the Follow panel drives (#35, #36). The
Follow panel refuses a Camera whose calibration cannot drive it with every missing field named,
and labels **estimated** geometry rather than measured
([operator-screen](../docs/operator-screen.md)).

## Units

| Unit | Meaning |
| --- | --- |
| **count** | A raw 16-bit VISCA position value. Pan/tilt positions are read from inquiry `81 09 06 12`, zoom from `81 09 04 47`. How to interpret a count as a coordinate is fixed by `mount.positionSpace` (see below). |
| **degree (°)** | Physical angle of the camera head or of the lens's horizontal field of view. |
| **counts/degree** | How many VISCA counts one degree of mechanical travel occupies. Multiply degrees by this to get a count delta. |
| **metre (m)** | Distance/width measured with a tape during the zoom sweep. |
| **ms** | Milliseconds. |
| **°/s** | Degrees per second of mechanical travel. |

### Position space

`mount.positionSpace` is `"signed"` or `"unsigned"` and applies to every count in that camera's
`mount`, `pan` and `tilt` blocks:

- **signed** — zero is the mechanical centre; positions run negative/positive as signed 16-bit
  values (`short` on the wire is the same 16 bits).
- **unsigned** — `0x8000` (32768) is the mechanical centre; positions are unsigned 16-bit.

The initial file leaves this null. The tool settles it with the four-move probe (`0x0000` then
`0x8000`) and the operator's answer about which move went to the mechanical centre. It is a
measurement, not an assumption: the research note records that both hypotheses fit the vendor docs.

**Counts become angles through the home, not through the space's zero:** with `home` being
`mount.homePanCounts`/`homeTiltCounts` (or the space's zero when no home is recorded),
`degrees = (count − home) / countsPerDegree`. Reading unsigned counts as if zero were the centre makes
the negative half of the travel unreachable, so a consumer that ignores the space or the home will
clamp a camera at 0° on one side.

### What a drive path needs

A camera may be driven when `mount.positionSpace`, `mount.inverted`, both home values,
counts/degree, the end-stop counts and `zoom.maxPosition` are measured, and the lens/geometry has
either a measured `zoom.hfovDegrees` table with an observed `zoom.wideEnd`, or a declared
`zoom.hfovEstimateDegrees` curve with its assumed direction. Speed may be measured (`speed`) or
declared (`speedEstimate`). `CameraCalibration.CanDrive` and `MissingMeasuredFields` in
`src/ShoresVid.Core/Follow` are that gate (the prototype mirrors them for layout);
`UsesEstimatedGeometry` says the drive rested on a declared value rather than a measurement, and
`EstimatedFields` records each declared field with its source (a speed field supplied by
`speedEstimate` is listed as `speedEstimate.<field>`, so a measured field is not marked estimated;
a null `latencyMs.commandToMotion` is listed as `latencyMs.commandToMotion` because Follow uses
ADR 0005's conservative 250 ms delay, and a measured delay clears it).
`MissingMeasuredFields` names whatever is absent. A measured `zoom.hfovDegrees` table wins whenever it has points, and a positive measured `speed`
wins per field over `speedEstimate`; a non-positive measured speed is treated as absent for fallback, and kept only when no positive estimate exists; `referenceDefaults` and any placeholder are for layout only.
The estimate is the **only** allowed substitute, and it is always labelled (ADR 0005).

`zoom.wideEnd` is normally required because research §4.2 leaves the direction of the zoom axis
OUTSTANDING. An estimate that is anchored at `0x0000` defines its own direction; the consumer may
use that, but must mark the geometry estimated rather than treating the direction as observed.

The prototype's example file is deliberately not drivable: every contract field is null, the address
is blank, and the illustrative numbers live in a non-contract `_exampleValues` block. Its non-contract
`_previewLatencyBudget` records the 100 ms estimate; the tool never writes either block and no loader
reads them.

## Top level

| Key | Type | Notes |
| --- | --- | --- |
| `schemaVersion` | integer | `1`. |
| `measuredAt` | string \| null | ISO-8601 timestamp of the last successful camera measurement; null until one completes. |
| `tool` | string | Producer path. |
| `notes` | string \| null | Free text about the file's state. |
| `cameras` | array | One entry per camera, in catalogue order. |

## Camera entry — the shared contract

| Key | Type | Unit | Meaning |
| --- | --- | --- | --- |
| `id` | string | — | `cam-1`, `cam-2s`, `cam-3`, `cam-4`. |
| `model` | string | — | `BirdDog X4 Ultra` or `Maki Ultra`. |
| `ip` | string | — | Static address on `192.168.10.0/24`. |
| `fixed` | boolean | — | True only for the Maki. A fixed camera has no pan/tilt/zoom to calibrate and is never a follower. |
| `status` | string | — | `uncalibrated`, `partial`, `calibrated`, or `fixed`. `calibrated` requires every block populated **and** an optical `latencyMs.commandToMotion`, which the tool cannot produce, so a tool-only run leaves `partial`. |
| `notes` | string \| null | — | Human context (mount location, findings). |
| `mount.position` | string \| null | — | Where the camera sits, e.g. "back left". Recorded by the operator. |
| `mount.inverted` | boolean \| null | — | True if the head is mounted upside down (Auto Inversion / tilt sign). |
| `mount.positionSpace` | string \| null | — | `signed` or `unsigned`; see above. |
| `mount.homePanCounts` | integer \| null | counts | Resting pan position when the run began. |
| `mount.homeTiltCounts` | integer \| null | counts | Resting tilt position when the run began. |
| `pan.countsPerDegree` | number \| null | counts/° | Derived from the pan sweep. |
| `pan.minCounts` | integer \| null | counts | Lowest pan read-back visited at the end stops. |
| `pan.maxCounts` | integer \| null | counts | Highest pan read-back visited at the end stops. |
| `pan.linearAtExtremes` | boolean \| null | — | True when the worst operator-fit residual ≤ 0.5°. **Null in range mode**, which assumes linearity and cannot test it. |
| `tilt.*` | same as `pan.*` | | Tilt equivalents. |
| `zoom.maxPosition` | integer \| null | counts | Highest zoom position read back. The vendor range is 0–0x4000 (16384), but it is only recorded when observed. |
| `zoom.hfovDegrees` | array of `{ position, hfov }` | counts, ° | The measured 9-point (or partial) zoom → horizontal angle-of-view table. Empty until measured. |
| `zoom.hfovEstimateDegrees` | array of `{ position, hfov }` | counts, ° | A declared vendor-derived curve, used only when `hfovDegrees` is empty. **Never a measurement** (ADR 0005). |
| `zoom.hfovEstimateSource` | string \| null | — | How the estimate was derived, e.g. the endpoints and the `0x0000` wide assumption. |
| `zoom.homePosition` | integer \| null | counts | Resting zoom position at the start of the run. |
| `zoom.wideEnd` | string \| null | — | `"low"` or `"high"`: which end of 0..max is wide. The vendor docs do not say, so it is observed; with an estimate, the estimate's own direction is used and marked estimated. |
| `speed.panDegPerSecondWide` | number \| null | °/s | Pan speed at the wide end, measured over at least 20° of travel **and** at least 300 ms. |
| `speed.panDegPerSecondTele` | number \| null | °/s | Pan speed at the tele end. |
| `speed.tiltDegPerSecondWide` | number \| null | °/s | Tilt speed at wide. |
| `speed.tiltDegPerSecondTele` | number \| null | °/s | Tilt speed at tele. |
| `speedEstimate.*` | object \| null | °/s | A declared conservative cap used per speed field when `speed.<field>` is null or non-positive and the estimate field itself is positive; `source` says it is not a measurement. A measured `0` (or negative) with no positive estimate is kept as that value and fails the drive gate. |
| `latencyMs.commandToMotion` | number \| null | ms | Command to first observed motion. **Null unless an optical measurement exists** (LED + 240 fps phone, research §7.1B). The tool never fills it; position polling cannot see the servo. |
| `latencyMs.positionPollLowerBoundMs` | number \| null | ms | A *lower bound* on command-to-motion from polling the position inquiry. Separate on purpose: it is not the latency, and Follow must not treat it as one. |
| `latencyMs.absolutePositionAccuracyCounts` | number \| null | counts | Worst absolute error after a commanded position. |

### Provenance fields (extra, not the contract)

These describe how a number was obtained and are safe for the app to ignore:

| Key | Meaning |
| --- | --- |
| `pan.derivation` / `tilt.derivation` | `operator-protractor least-squares fit` or `mechanical-range: … linearity assumed`. |
| `pan.maxResidualDegrees` / `tilt.maxResidualDegrees` | Worst residual of the operator fit (null in range mode). |
| `pan.samples` / `tilt.samples` | Number of usable operator sweep points; null in range mode. |
| `speed.method` | How °/s was measured. The tool times an absolute move of at least 20° at speed code 10 from the first observed motion to the last position change, polling the position either side; that includes acceleration but excludes command latency and the final settle. |
| `speed.speedCode` | Speed code used for the measurement (10). |
| `speedEstimate.source` | Why the declared cap exists and that it is not measured. |
| `latencyMs.commandToMotionMethod` | Why `commandToMotion` is null and what the poll figure is, e.g. `NOT a command-to-motion measurement. …`. |
| `latencyMs.positionPollIntervalMs` | Poll interval used for the lower bound (10 ms). |
| `latencyMs.commandToAck` | Reserved; null today. |
| `latencyMs.absolutePositionAccuracyMeanCounts` | Mean absolute error across the accuracy moves. |
| `latencyMs.absolutePositionAccuracySamples` | Number of accuracy moves (5). |
| `referenceDefaults.*` | Vendor/document reference numbers. **Never measurements.** |

## How the numbers were derived

- **Counts/degree, operator method (documented runbook):** command nine positions across the
  visited travel, read each back, and read the physical angle off a protractor taped under the
  head. Fit `counts = a·angle + b` by least squares; `countsPerDegree = a`. Residuals are reported
  in degrees; `linearAtExtremes` is false when the worst one exceeds 0.5°.
- **Counts/degree, range method (fallback):** command the mechanical end stops in the settled
  position space, read the clamped span, and divide by the vendor mechanical range (pan 340°,
  tilt 120°). This assumes the encoder is linear across the travel and is labelled as such;
  `linearAtExtremes` and `samples` stay null so the file does not claim a test it did not run.
- **HFOV:** tape a target of measured width `W` at measured distance `D`; the tool computes
  `2·atan(W / (2D))`. Store the read-back zoom position with each point. Interpolate the table and
  `f_px = (W_px/2) / tan(hfov/2)` in the app; do not assume 60° or 3.5°.
- **Speed:** `Δangle / elapsed`, with `Δangle = Δcounts / countsPerDegree`. The move must be at least
  20° of travel and at least 300 ms: a ~30-count move is dominated by the command delay and the
  acceleration ramp, so it measures latency rather than speed. Shorter moves are discarded and the
  field stays null. The interval starts at the first observed motion and ends at the last position
  change, so it includes acceleration but excludes command latency and the final settle; that is
  stated in `speed.method`.
- **Command-to-motion:** the tool cannot measure this. It polls pan/tilt every 10 ms after a small
  absolute move and records the first read-back difference in `latencyMs.positionPollLowerBoundMs`,
  with the resolution (poll interval + inquiry round trip) written into
  `latencyMs.commandToMotionMethod`. `latencyMs.commandToMotion` stays **null** until someone runs
  the optical method (LED in frame + 240 fps phone, research §7.1B) and types the result in. That
  is also why a tool-only run leaves `status: "partial"`: `calibrated` requires the optical figure.
- **Absolute-position accuracy:** command five positions around home, read back each, and record the
  worst absolute difference in counts.

## What a failed run leaves behind

If a camera does not answer — host unreachable, no VISCA reply, malformed reply, or a rejected
command — the tool prints the ICMP/TCP/VISCA evidence and does **not** update that camera's entry.
Existing entries for other cameras are preserved. A failure is a finding to record, not a reason to
invent a number.

## Re-running after a camera is swapped

1. Give the replacement the same static IP (or update `ip` here) and confirm `/about` reports the
   model you expect.
2. Disable Camera tracking, SpeedByZoom, Digital Zoom and Teleconvert (see the runbook).
3. Run `dotnet run --project tools/ShoresVid.Calibration -- --camera <id> --dry-run` to review the
   packets.
4. Run the same command without `--dry-run`, answer the mount and protractor prompts, and confirm
   the new numbers were written.
5. `git diff calibration/cameras.json` — only the swapped camera's entry should change. Commit the
   diff with the swap.

A run for one camera rewrites only that camera's entry and refreshes `measuredAt`. Cameras not
selected are left exactly as they were.
