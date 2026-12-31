# Calibration runbook — the powered-up session

This is the script for the one session that fills in `calibration/cameras.json` with real numbers.
It assumes the cameras are powered and reachable; the tool itself refuses to guess when they are
not. Plan roughly 20–30 minutes per X4 Ultra: most of it is standing at a wall with a tape measure.

## 1. Preconditions

On the livestream PC (`192.168.10.101/24`):

- [ ] All three X4 Ultras are powered and on the same VLAN as the PC, at `.183` (cam-1), `.149`
      (cam-3), `.136` (cam-4). The Maki is at `.137` and is only checked as present; it is fixed.
- [ ] `ping 192.168.10.183`, `.149`, `.136` answer, and `http://<ip>:8080/about` reports
      `HardwareVersion: BirdDog X4 Ultra`. Note the `FirmwareVersion` for each. Absolute
      positioning is claimed only from 6.1.24; the API collection says 6.1.31.
- [ ] Windows Firewall allows UDP 52381 both ways for the tool.
- [ ] Companion's `birddog-ptz` connections are disabled. UDP 52381 has no lock: a second
      controller will contend for the camera's two command sockets and quietly move the lens.
- [ ] On each camera, by hand in the OSD/BirdUI: **Camera tracking = Off**, **SpeedByZoom = Off**,
      **Digital Zoom = Off**, **Teleconvert = Off**, **Image Freeze = Off**, **L/R Set = STD**,
      **Auto Inversion** set to match the mount. Clear preset 0 if one is stored.
- [ ] Camera 2S (Maki) is marked fixed in the file. Do not run pan/tilt/zoom calibration against
      it; it is a box camera and never a follower.

## 2. Before touching a camera

From the repository root:

```powershell
dotnet build tools/ShoresVid.Calibration/ShoresVid.Calibration.csproj
dotnet test  tools/ShoresVid.Calibration/tests/ShoresVid.Calibration.Tests.csproj

# Review every packet first. This sends nothing and writes nothing.
dotnet run --project tools/ShoresVid.Calibration -- --dry-run

# Optional: see only one camera's plan.
dotnet run --project tools/ShoresVid.Calibration -- --camera cam-1 --dry-run
```

The dry run prints the plan a live run executes, built by the same code with the assumed read-backs
shown at the top. Check it against `docs/research/birddog-x4-visca.md` §1–2: 8-byte header, `01 10`
for inquiries, `81 01 06 02 …` pan/tilt, `81 01 04 47 …` zoom, nibble-encoded positions, sequence
numbers starting at 1. The speed, latency and accuracy moves are listed separately because their
targets depend on the counts-per-degree fit.

## 3. Stage the physical measurements

Per camera you will need:

- A **360° protractor** printed on A3 or larger, taped flat under the camera and centred on the pan
  axis. Tape a thin pointer to the rotating head — do not force the head.
- A **flat wall** at least 5 m from the lens, with a tape measure along it.
- A **framing target** of known width (a printed bar or two tape marks), or a tape measure across
  the visible width at the wall.
- A phone on a tripod at 240 fps, for the optical command-to-motion check. That check is optional
  for the tool's run but it is the only way `latencyMs.commandToMotion` ever gets a value.

Record the distance `D` from the lens to the wall once, and the visible width `W` at each zoom
point. The tool turns them into HFOV; do not compute the angle by hand.

## 4. Run one camera at a time

Start with cam-1, then cam-3, then cam-4. Keeping to one camera per run makes a failure easy to
attribute and makes the output file easy to review.

```powershell
dotnet run --project tools/ShoresVid.Calibration -- --camera cam-1
```

The interactive run does, in order:

1. **Reachability evidence.** Prints ICMP, TCP 8080 and `/about` firmware before sending VISCA. If
   VISCA then fails, that evidence is the diagnosis.
2. **Resting position.** Reads pan/tilt (`81 09 06 12`) and zoom (`81 09 04 47`). These become
   `mount.homePanCounts`, `mount.homeTiltCounts` and `zoom.homePosition`.
3. **Mount.** Asks for the mount position and whether the head is inverted. Answer in the camera's
   own terms, from the booth's point of view.
4. **Position space.** Commands `0x0000/0x0000` then `0x8000/0x8000` and shows both read-backs, then
   asks whether the **`0x0000` move** put the head at the mechanical centre (not an end stop). Answer
   honestly: this decides whether counts are signed (zero = centre) or unsigned (`0x8000` = centre).
   If you are unsure, watch the head, not the numbers — the question names the first move for a
   reason.
5. **End stops.** Drives to the mechanical limits in the settled space and reads the clamped span.
   These become `pan.minCounts`/`maxCounts` and `tilt.minCounts`/`maxCounts`.
6. **Pan sweep.** Nine points across the travel. At each, put the pointer on the protractor and
   type the measured angle in degrees, relative to the resting position. Blank skips a point. A fit
   needs at least two distinct angles, and nine is the documented target.
7. **Tilt sweep.** Same, nine measured angles.
8. **Zoom sweep.** Nine zoom positions from `0x0000` to `0x4000`. At the first, answer whether
   `0x0000` is the wide end. At each, type the visible target width and the distance in metres.
   Blank skips that point; at least two points are needed for a usable table.
9. **Speed.** Times an absolute move of at least 20° at speed code 10 at wide and tele, for pan and
   for tilt, reading the position before and after. The clock runs from the first observed motion to
   the last position change, so it excludes command latency and the final settle but includes
   acceleration. A move shorter than 20° or 300 ms is discarded rather than reported: over a few
   dozen counts the poll interval, not the servo, sets the number.
10. **Latency and accuracy.** Polls position every 10 ms after a small move and records a
    command-to-motion **lower bound** in `positionPollLowerBoundMs` (never in `commandToMotion`),
    then commands five positions around home and records the worst count error.

Each read-back is taken only after the position inquiry has been unchanged for three polls (at
least 2 s, 60 s cap). Do not replace this with "wait for completion plus a short delay": on firmware
6.2.04 the completion can arrive before the head moves, and a full 340° pan at speed code 10 takes
about 20 s. If a run reports that the end stops did not separate, that is this failure mode, not a
camera fault.

The tool writes `calibration/cameras.json` after each successful camera and leaves every other
entry untouched. `measuredAt` is refreshed. `status` becomes `calibrated` only when pan, tilt, zoom,
speed and accuracy blocks are all populated **and** an optical command-to-motion figure has been
recorded; otherwise it is `partial`, which is honest. The tool cannot measure that delay — see step 10
and §5.

### Range fallback (no protractor)

For a quick check, `--angles range` (or `--non-interactive`) derives counts/degree from the visited
end stops over the vendor mechanical range, and skips the HFOV table and speed measurements. It is
labelled in `pan.derivation`/`tilt.derivation` as assuming linearity, and it leaves
`linearAtExtremes` and `samples` null because it has no operator readings. It is **not** a substitute
for the operator run when Follow will be trusted at tele.

## 5. What to record

For each camera, keep the tool's console output alongside the JSON diff:

- mount position, inversion, position space;
- home pan/tilt/zoom counts;
- the nine pan angles, nine tilt angles, and the residuals;
- the nine zoom widths/distances and the resulting HFOV points;
- wide/tele speed and the position-poll lower bound, clearly not the optical latency;
- firmware version and any command the camera rejected (`90 60 02` / `90 60 03` etc.).

Then run the optical command-to-motion check from `docs/research/birddog-x4-visca.md` §7.1B (laser
pointer, LED, phone at 240 fps) and type that one number into `latencyMs.commandToMotion` by hand,
with `latencyMs.commandToMotionMethod` saying it was the optical method. That is the only way the
field is ever filled; the tool leaves it null, and a later re-run of the tool keeps the hand-typed
value (and any other measured field it did not retest) rather than erasing it.

If a camera fails, copy the whole `FAILED …` block, including the ICMP/TCP/VISCA evidence, into the
ticket. That is the finding.

## 6. Judging a failed camera

A failure is a finding, not a blocker. Do not fill the JSON with plausible numbers to get past it.

| Symptom | What it means | What to do |
| --- | --- | --- |
| `host unreachable` | No ICMP, no TCP 8080 and no VISCA reply. Off, on Wi-Fi/another VLAN, or a wrong address. | Check power and the UniFi client list; record the addresses that did answer. |
| `no VISCA reply` | The host answers ICMP or TCP but never UDP 52381. | Check firewall and that VISCA-IP is enabled; confirm Companion is not holding the sockets. |
| `malformed VISCA reply` | A datagram arrived but the header/length/payload did not parse. | Capture it (Wireshark, `udp.port == 52381`). The position-reply layout is not vendor-documented; do not guess it into the parser. |
| `camera rejected a command` | `90 60 02` (syntax/parameter) or `90 60 03` (both command sockets busy), `90 6y 41` (wrong state). | Re-read the exact command and speed ranges; close the menu/standby; check firmware supports absolute positioning. |
| `measurement failed` | The camera answered but the sweep could not produce a trustworthy fit (too few angle samples, span too small). | Re-run with the protractor and a full travel; do not lower the threshold to make it pass. |

Record the camera as uncalibrated in `calibration/cameras.json` (the tool already leaves it alone)
and re-run when it is healthy.

## 7. How the app consumes the file

Core's Follow calibration loader and framing controller are implemented and tested offline (#30). At
startup the operator session loads the calibration file named by the config's `calibrationFile` and
injects the resulting `CalibrationSet` into the camera command service and the Follow runtime the
operator screen drives, so guarded Follow steering and steering travel use the same file (#31,
#35, #36). If that file is missing after validation, unreadable or malformed at session start, the
session logs `calibration.load.failed` with structured `path` and `reason` fields and continues
without calibration; guarded Follow steering and the Follow panel then refuse for want of
calibration. The Follow panel shows the refusal reason, including every missing field, and says
**estimated** whenever ADR 0005's declared estimate is used
([`operator-screen.md`](../operator-screen.md)). Core's Follow module treats the file for each
camera as follows:

- **Unavailable:** when the Follow drive gate is missing any required measurement:
  `mount.positionSpace`, `mount.inverted`, both homes, pan/tilt `countsPerDegree` and end stops,
  `zoom.maxPosition`, a lens geometry (a measured table with observed `zoom.wideEnd`, or the
  declared curve), or speed (measured or declared). Follow is refused and the reason names every
  missing field. Never substitute raw `referenceDefaults`; they are vendor reference numbers, not
  this camera's geometry.
- **Estimated geometry (ADR 0005):** when `zoom.hfovDegrees` is empty but
  `zoom.hfovEstimateDegrees` is not, Core runs on the vendor-derived curve and marks the geometry
  **estimated**; the estimated fields and their sources are recorded, and the Follow panel and
  tiles say **estimated**, not measured or calibrated. `status: "partial"` with a mechanical-range
  derivation means the scale is assumed linear, not unavailable. A non-empty `zoom.hfovDegrees`
  table always wins over the declared curve, and measured speed wins per field over `speedEstimate`.
- **Angle to counts:** `counts = angleDegrees × pan.countsPerDegree` (same for tilt), added to the
  current position in the camera's `mount.positionSpace`. The sign of tilt comes from
  `mount.inverted`.
- **Pixels to angles:** interpolate the measured `zoom.hfovDegrees` by `zoom.position`, or
  `zoom.hfovEstimateDegrees` when the measured table is empty, then
  `f_px = (previewWidthPx / 2) / tan(hfov / 2)` and
  `angle = atan((x − width/2) / f_px)`. Use the full `atan`, not a linear pixel factor: the gain
  changes by about 19× across the zoom range.
- **Speed and latency:** use the measured wide/tele speed when it exists to cap angular velocity.
  With no measured speed, cap conservatively and run closed-loop. Predict with the preview latency
  plus `latencyMs.commandToMotion` when an optical figure exists; otherwise use a conservative
  250 ms assumption, never the poll bound. `positionPollLowerBoundMs` is **not** that figure: it is
  a poll-resolution lower bound and must not be added to the prediction as if it were the camera's
  delay.
- **Maki:** `fixed: true`; it has no Follow and is used as the fixed picture reference.

Do not copy the reference app's PTZOptics constants (58° wide, linear pixel factor). The measured
14.4 counts/degree happens to match it, but the X4's own endpoints and the full `atan` conversion
are what the app uses.

## 8. After the session

- [ ] `dotnet test` still passes.
- [ ] `git diff calibration/cameras.json` shows measured numbers only for cameras that answered,
      and `referenceDefaults` is unchanged.
- [ ] `commandToMotion` is either the optically measured figure you typed in, or null — never the
      position-poll lower bound.
- [ ] Every unmeasured camera still has `null` fields and `status: "uncalibrated"`.
- [ ] Commit the calibration with the firmware versions and any failed-camera finding noted in the
      commit body.
