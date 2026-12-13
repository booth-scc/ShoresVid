# BirdDog X4 Ultra over VISCA over IP — what a Follow controller can rely on

Ticket: [#2](https://github.com/booth-scc/ShoresVid/issues/2) · Landed on `integration/shoresvid-v1` (moved from the throwaway `research/birddog-visca` branch on 2026-12-09)
Author: research subagent · Date: 2026-12-08
Environment: Windows 11 livestream PC, `192.168.10.101/24`, NDI 6 Tools, .NET 10.

**Status: the three X4 Ultras were offline, so no packet captures exist.** Every number below is
tagged with where it came from. Anything that needs hardware is listed as **OUTSTANDING** with the
exact test to run, not guessed. The network recon *was* measured and is in §0.1.

Legend:

| Tag | Meaning |
| --- | --- |
| **MEASURED** | Observed on this network/PC in this session. |
| **VENDOR** | Stated by a BirdDog document (source S-number in brackets). |
| **SPEC** | Stated by the Sony VISCA/VISCA-IP specification, which BirdDog inherits but does not restate. |
| **THIRD-PARTY** | Reverse-engineered by an unrelated open-source project; corroboration only. |
| **INFERENCE** | My synthesis from the above; not stated by any document. Treat as a hypothesis. |
| **OUTSTANDING** | Not resolvable without the cameras; test specified in §10. |

---

## 0. The short version

### 0.1 Recon actually performed (MEASURED)

- Ping sweep of `192.168.10.1–254`, 500 ms timeout. Alive: `.1 .2 .3 .4 .5 .6 .7 .18 .31 .101 .105 .189 .200 .204 .205 .210`.
- VISCA-IP probe: `01 00 00 05 00 00 00 01 81 09 06 12 FF` sent to UDP 52381 on every alive host. **Zero replies.**
- TCP probe (80/443/8080/52381/5000/5961/4001): no host accepted TCP 52381 (VISCA is UDP, so this was only a sanity check). `.31` is a Visual Productions **B-Station 2**, `.210` a Visual Productions **QuadCore** (both `Server: ...visualproductions.nl`). `.159` (ATEM) did not answer ping.
- Conclusion: no BirdDog camera, and no ATEM, is reachable on `192.168.10.0/24` right now. If the cameras are powered but on Wi-Fi or another VLAN, this sweep would also miss them — check the UniFi client list before re-running §10.

### 0.2 The numbers a Follow controller needs

| Quantity | Value | Status | Source |
| --- | --- | --- | --- |
| Control transport | UDP **52381**, VISCA over IP | VENDOR | S1, S3 |
| Packet header | 8 bytes: `01 00` set / `01 10` inquiry / `01 11` reply, 16-bit BE length, 32-bit BE sequence, echoed | VENDOR | S1 |
| Absolute pan/tilt | `81 01 06 02 vv ww 0p0p0p0p 0t0t0t0t FF`, 16-bit positions, speed bytes `vv` 01–24, `ww` 01–21 | VENDOR | S1 |
| Absolute zoom | `81 01 04 47 0p0q0r0s FF` | VENDOR | S1 |
| Pan mechanical range | ±170° | VENDOR | S2 p7 |
| Tilt mechanical range | −30° … +90° | VENDOR | S2 p7 |
| Counts ↔ degrees | **14.4 counts/°** on pan and tilt, all three X4 Ultras, from the clamped end-stop span over the vendor mechanical range | MEASURED (range method, 2026-12-10) | `calibration/cameras.json` |
| Position-space zero | **signed** 16-bit. Zero is the mount reference, not the middle of travel: tilt zero sits 30° above the low stop | MEASURED (2026-12-10) | `calibration/cameras.json` |
| Linearity over full range | **assumed** by the end-stop method; not yet measured point-by-point | OUTSTANDING (protractor sweep) | — |
| Zoom position range | `0x0000`–`0x4000` (0–16384) confirmed on the wire; meaning of 0 = wide or tele still **unverified** | MEASURED (range) / OUTSTANDING (direction) | S4, `calibration/cameras.json` |
| Horizontal AOV | 60° (W) – 3.5° (T), 20× optical, f = 6.25–125 mm | VENDOR | S2 p7 |
| AOV vs zoom position | **no published curve**; three candidate models disagree 5× at mid-zoom | OUTSTANDING | S2 |
| Pan speed codes | `0–24` (Direct) / `01–24` (Absolute); extended `0–255` | VENDOR | S1 |
| Tilt speed codes | `0–20` (Direct) / `01–21` (Absolute); extended `0–255` | VENDOR | S1 (internally inconsistent) |
| Speed in °/s | pan 1.7–80 °/s, tilt 1.7–60 °/s at the mechanical limits; **per-code mapping not published**; speed code 10 measured at **14.3–14.5 °/s pan, 10.4–12.6 °/s tilt** on all three X4s | VENDOR (endpoints) / MEASURED (code 10, 2026-12-13) / OUTSTANDING (full mapping) | S2 p7, `calibration/cameras.json` |
| SpeedByZoom | default **On**, OSD/BirdUI only — no VISCA or documented REST control | VENDOR | S2 p24 |
| Position read-back | individual inquiries `81 09 06 12` (pan/tilt) and `81 09 04 47` (zoom). The 103-byte block inquiry **does not contain PTZ position** | VENDOR | S1 |
| Tracking off | `81 0B 07 01 03 FF` (variant `81 0A 11 54 03 FF`) | VENDOR | S1 |
| Tracking state read-back | block inquiry EE, reply byte index **71**: `02` on, `03` off, `00` unsupported | VENDOR | S1 |
| In-flight command limit | 2 sockets; 3rd command may get `90 60 03 FF` (buffer full) | VENDOR + SPEC | S1, S6 |
| Controllers at once | protocol allows several (Sony says 5); no session, no lock; X4-specific limit untested | SPEC + OUTSTANDING | S6 |
| ACK / completion | `90 4y FF` / `90 5y FF`, `y` = socket | VENDOR | S1 |
| Command → ACK RTT | **not measured** | OUTSTANDING | — |
| Absolute-move completion time | **not measured** | OUTSTANDING | — |
| Safe inquiry poll rate | **not measured**; start at 10 Hz, one outstanding inquiry | OUTSTANDING | — |
| Command → first motion | **not measured** | OUTSTANDING | — |
| NDI HX3 glass-to-glass | **≤ 100 ms** certification target ("under 100 ms on average") = up to ~6 frames at 60 fps | VENDOR | S7 |
| NDI preview latency on this PC | **not measured** | OUTSTANDING | — |

#### Measured on the rig, 2026-12-10

The three X4 Ultras answered on UDP 52381 and were measured with `tools/ShoresVid.Calibration`
(firmware `X4E_FW6.2.04`). The full record is `calibration/cameras.json`; the procedure is
`docs/calibration/runbook.md`.

| Camera | Home pan/tilt (counts) | Home zoom | Pan end stops | Tilt end stops | counts/° |
| --- | --- | --- | --- | --- | --- |
| cam-1 | −997 / −78 | `0x1302` | −2448 … +2448 | −432 … +1296 | 14.4 both |
| cam-3 | +10 / −61 | `0x1A2D` | −2448 … +2448 | −432 … +1296 | 14.4 both |
| cam-4 | −682 / −192 | `0x0000` | −2448 … +2448 | −432 … +1296 | 14.4 both |

The 14.4 counts/° is the vendor mechanical range divided by the clamped span (340° pan, 120° tilt);
linearity is assumed, not yet tested. The number coincidentally matches the reference app's
PTZOptics constant, which is a reason to verify it with the protractor, not to copy it. Tilt is not
symmetric about zero: 0 is 30° above the low stop, so it is not the midpoint of travel.

The position scale is stable across the three cameras and both axes, so a swapped X4 should be
re-checked (end stops, home, zoom) rather than assumed identical. HFOV, the wide/tele direction and
optical command-to-motion remain unmeasured until the protractor/tape session; speed was measured in
the 2026-12-13 sweep below.

An absolute move is acknowledged but the completion reply is not a dependable "move finished"
signal on this firmware; a full 340° pan at speed code 10 takes about 20 s. The tool confirms every
move by polling `81 09 06 12` / `81 09 04 47` until the position is unchanged.

#### Measured on the rig, 2026-12-13 (speed sweep)

The same three cameras were swept again for speed. Before the run, Tracking, SpeedByZoom, Digital
Zoom, Teleconvert and Image Freeze were confirmed off in the camera menus, and Companion's BirdDog
connections were disabled so nothing else held the UDP 52381 sockets. Each figure is an absolute
move of at least 20° at speed code 10, timed from the first observed motion to the last position
change by polling the position inquiry; command latency and the final settle are excluded and
acceleration is included.

| Camera | Pan wide / tele (°/s) | Tilt wide / tele (°/s) | Poll lower bound |
| --- | --- | --- | --- |
| cam-1 | 14.3 / 11.8 | 12.3 / 12.0 | 140 ms |
| cam-3 | 14.5 / 14.3 | 12.4 / 12.6 | 139 ms |
| cam-4 | 14.5 / 14.0 | 10.4 / 10.4 | 139 ms |

Two caveats belong with the table. First, which end of the zoom axis is wide is still **not
observed**: `0x0000` was supplied as `--wide-end low` on the assumption already declared in ADR 0005,
and `zoom.wideEnd` stays null, so "wide" here means "the `0x0000` end". Second, the spread is real:
pan is 14.3–14.5 °/s on all three except cam-1's tele figure, and cam-4's tilt sits about 17 % below
cam-3's, so a single run per camera does not separate mechanism from measurement noise. Every camera
still reports 0 counts of absolute-position error over the five accuracy moves taken from its
resting position.

---

## 1. Absolute positioning

### 1.1 What the camera accepts

The X4 command reference documents the two absolute commands, plus preset recall [S1]:

```
PTZ Absolute  81 01 06 02 vv ww 0p 0p 0p 0p 0t 0t 0t 0t FF
Zoom Direct   81 01 04 47 0p 0q 0r 0s FF
Preset recall 81 01 04 3F 02 qq FF          (qq = 00–3F)
```

with `vv` = pan speed 01–24, `ww` = tilt speed 01–21. Positions are four nibbles each, i.e. a
16-bit big-endian value written as four bytes that each carry one hex digit (`0x03E8` → `00 03 0E 08`).
The command payload is 15 bytes for pan/tilt and 9 bytes for zoom, so the full datagram is:

```
01 00 00 0F <seq:4> 81 01 06 02 0A 0A 00 00 00 00 00 00 00 00 FF   # pan=0x0000, tilt=0x0000 (meaning depends on signed/unsigned, see §10.4)
01 00 00 09 <seq:4> 81 01 04 47 00 00 00 00 FF                     # zoom position 0
```

Absolute positioning is claimed only from **firmware 6.1.24** ("Support added for absolute
positioning", release notes dated 6/20/25) [S5]. The API 2.1 collection says "fully supported on the
X5 Ultra (from firmware 6.1.034) and X4 Ultra (from Firmware 6.1.31)" [S4]. The release note does not
say which interface gained the feature, so **read `/about` → `FirmwareVersion` before trusting
`81 01 06 02` on these cameras**; this is OUTSTANDING (one GET, §10 step 2).

### 1.2 Ranges: what is documented, and what is not

Documented: the mechanical range is ±170° pan and −30…+90° tilt [S2 p7]. Nothing in the X4 manual
or the X4 VISCA reference ties that range to position codes [S1][S2]. The command field is 16 bits,
which is the only hard constraint on the accepted values.

The vendor's REST API 2.1 collection contains a test script that asserts the read-back ranges
`X-Axis ∈ [−12992, 12208]`, `Y-Axis ∈ [−6860, 5620]`, `Z-Axis ∈ [0x0000, 0x4000]` [S4]. Those are
**test tolerances, not a documented scale**:

- They are asymmetric, so either the test bounds are padded or the mechanical centre is not 0.
- Interpreted as a full mechanical span, X gives 25 200 counts / 340° = **74.1 counts/°** and
  Y gives 12 480 counts / 120° = **104 counts/°**. VISCA normalises both axes into one 16-bit
  position space, so a 40 % split between them is implausible; that makes the bounds look like
  padded sample limits rather than a unit conversion.
- Z is different: `0x4000` is exact and repeated in the vendor test, so take `0–16384` as the real
  mechanical range. (The command field can hold `0xFFFF`, so this is a mechanical limit, not a field
  width.)

Two coherent mappings survive, and they differ by 20 %:

| Hypothesis | Counts per degree | Where it comes from |
| --- | --- | --- |
| H1: full 16-bit space spans the full mechanical range (`0x0000` = one end, `0xFFFF` = the other, or signed `±32767` = ±170°) | **192.75** (0.00519°/count) | arithmetic on S2 + 16-bit field |
| H2: signed mapping at 160 counts/° (±170° = ±0x6A40, ±90° = ±0x3840), used by Sony-compatible PTZ blocks | **160** (0.00625°/count) | S12; not a BirdDog doc |

The position scale is not constant across BirdDog models: the Companion module encodes P100 pan as
`±175° = ±0x08DA` (**12.95 counts/°**) and P200 as `±175° = ±0x067B` (**9.48 counts/°**)
[THIRD-PARTY, S8]. That is a 36 % difference between two BirdDog models, so "it's BirdDog, therefore
it's X counts/degree" is not a valid inference. **Do not hard-code either H1 or H2.**

Also unknown: whether position is signed (0 = centre, negatives as two's complement) or unsigned
(`0x8000` = centre). The REST read-back returns negative numbers (e.g. `X-Axis: "-1"`), which proves
the REST layer is signed; it does not prove the VISCA wire format is. The four-move test in §10.4
settles zero and scale in one pass.

### 1.3 What this means for Follow

You can command absolute pan/tilt/zoom today (subject to firmware). You cannot convert a pixel error
to counts until each camera is calibrated. Plan for a per-camera `(countsPerDegreePan,
countsPerDegreeTilt, panZeroCount, tiltZeroCount, tiltSign)` record learned at install, not a
constant in source.

A useful scale check: at 192.75 counts/°, one count is 0.00519°. In a 1080p preview at full tele
(3.5° AOV, f_px ≈ 31 400 px) that is **≈ 2.9 pixels per count**; at full wide it is ≈ 0.15 px per
count. At tele, position quantisation is visible, so absolute targets should be sent as continuous
updates or interpolated, not as sparse integer steps.

---

## 2. Read-back

### 2.1 The block inquiry does **not** contain pan/tilt/zoom position

`81 09 7E 7E EE FF` returns the full 103-byte state block [S1]. Its data map covers exposure
(11–22), white balance (23–27), image processing (28–58), colour matrix (59–70), AI tracking (71–90),
focus/lens (80–87), system (81–98) and terminators (99–102) — the vendor's section ranges overlap;
the index numbers are what matter. **There is no pan, tilt or zoom position anywhere in it.** Use EE
for tracking state and exposure state, never for "where is the camera".

Datagram layout (offsets are into the whole UDP datagram, matching S1's index numbering):

```
bytes 0–1    01 11            reply type
bytes 2–3    00 5F            payload length 95 (103 − 8-byte header)
bytes 4–7    <seq>            echo of the request sequence
bytes 8–9    90 50            VISCA reply header
byte  10     EE               block id
bytes 11–98  state            (index 71 = AI tracking status)
bytes 99     reserved
byte  100    A5
byte  101    5A
byte  102    FF
```

Validate `A5 5A FF` and the echoed sequence before decoding. Two documentation traps:
the "103 bytes" figure includes the 8-byte IP header (payload is 95, not 103), and `90 50` is also
the prefix of every ordinary inquiry reply, so length is what distinguishes them.

### 2.2 The position inquiries are the only VISCA position source

S1 gives the transmit bytes and nothing else:

```
Pan/Tilt Inq  01 10 00 05 <seq> 81 09 06 12 FF
Zoom Inq      01 10 00 05 <seq> 81 09 04 47 FF
```

The reply layout is **not documented by BirdDog**. The expected shape, from Sony VISCA and the
X4's own 4-nibble command encoding, is:

```
01 11 00 0B <seq> 90 50 0p 0p 0p 0p 0t 0t 0t 0t FF   # pan/tilt, 11-byte payload
01 11 00 07 <seq> 90 50 0p 0p 0p 0p FF               # zoom, 7-byte payload
```

Do **not** copy Sony's own reply for the FR7: that camera returns five nibbles per axis and
`0x6000` zoom [S6], while the X4 command takes four nibbles and the REST API tops out at `0x4000`
[S1][S4]. Capture one reply and pin the layout before writing a parser (OUTSTANDING, §10 step 3).

### 2.3 REST gives a second, independent position read

`GET http://<camera>:8080/birddogptzcontrol` returns [S4]:

```json
{ "FocusMode": "Auto", "Menu": "Off", "X-Axis": "9323", "Y-Axis": "338", "Z-Axis": "16384" }
```

(Example response is labelled X1 Ultra in the vendor collection; the endpoint is documented for the
X-series, not per-model.)

This is the only vendor-documented way to read position that does not depend on an undocumented
VISCA reply shape. It is HTTP over TCP, so it is retryable and ordered. The vendor test script bounds
are quoted in §1.2. The same endpoint also accepts `POST` with `X-Axis`/`Y-Axis` (absolute) or
`{"Zoom":"tele"}` (relative), plus query parameters `PanTilt=home|up|down|left|right|upleft|upright|downleft|downright|stop`,
`Focus=in|out|stop`, `Zoom=tele|wide|stop` [S4]. That makes REST a viable **fallback control path**
and a **cross-check** for the VISCA count scale, but its timing and speed behaviour are undocumented.

### 2.4 Correlation, latency, polling

- Correlation is by **sequence number**: it is 32-bit in the header and the camera echoes it in the
  reply [S1]. Replies are not guaranteed to arrive in request order for commands (Sony's sockets can
  complete out of order); inquiries are answered in order and do not consume a socket [S6]. Always
  match on sequence and reply type, never on arrival order.
- Round-trip latency and maximum poll rate are **OUTSTANDING**. Start at 10 Hz with one outstanding
  inquiry and a 100 ms timeout; raise only if the capture shows headroom. A 103-byte reply at 10 Hz is
  ~8 kbit/s, so bandwidth is not the constraint.
- For Follow, poll at the preview frame rate or slower (5–10 Hz is likely enough for a dead-zone
  controller); the servo loop should run on the last known position plus commanded deltas, not on a
  blocking read.

---

## 3. Speed semantics

S1 exposes three speed concepts:

| Form | Bytes | Documented range |
| --- | --- | --- |
| `PTZ Direct` `81 01 06 01 VV WW 0p 0q FF` | 1 byte each | pan 0–24, tilt 0–20 |
| `PTZ Direct Extended` `81 01 06 11 0V 0V 0W 0W 0p 0q FF` | 2 bytes each | 0–255 "linear" |
| `PTZ Absolute` `81 01 06 02 vv ww …` | 1 byte each | pan 01–24, tilt 01–21 |

The datasheet's only °/s numbers are the mechanical endpoints: pan **1.7–80 °/s**, tilt
**1.7–60 °/s** [S2 p7]. No document maps a code to a rate. If the mapping were linear, pan would be
`1.7 + (80−1.7)(code−1)/23` ≈ 3.4 °/s per step and tilt ≈ 3.1 °/s per step; there is no evidence for
that, and these mechanisms are usually accelerated near the top.

Two complications make a fixed model unsafe:

1. **SpeedByZoom is On by default** (OSD → P/T/Z), and "adjusts pan/tilt speed based on zoom level,
   automatically slowing down when zoomed in" [S2 p24]. There is **no VISCA command and no documented
   REST field** for it. If it is left On, the same speed code means different °/s at wide and tele,
   and the mapping changes as Follow zooms. Turn it Off by hand in the OSD (§8.2), or learn the
   mapping as a function of zoom.
2. Firmware 6.3.48 added extended zoom-speed behaviour and changed zoom speed tables [S5]; speed
   behaviour is firmware-dependent.

**Answer to the ticket's question:** a speed value does not have a stable meaning in °/s that can be
read from a document, and it is not safe to model from the datasheet endpoints. The controller must
learn pan and tilt rates at runtime (a small lookup table per camera, per zoom regime), or drive
closed-loop on measured position instead of open-loop on speed. The extended 0–255 form is the better
basis for a learned table (finer resolution), but its byte encoding is ambiguous — see §9.

---

## 4. Zoom and angle of view

### 4.1 The published numbers do not close

[S2 p7]: 20× optical, f = 6.25–125 mm, horizontal AOV 60° (W) – 3.5° (T), vertical 35°–2.0°,
diagonal 66.6°–4.0°, 1/1.8" sensor.

Check them as a rectilinear lens:

- Wide requires sensor width `2 × 6.25 × tan(30°) = 7.22 mm`.
- Tele requires sensor width `2 × 125 × tan(1.75°) = 7.64 mm`.

A single sensor cannot be both, so at least one endpoint is rounded: either the wide angle is
~63°, or the tele angle is ~3.3°. The tele trio (3.5 / 2.0 / 4.0) is internally consistent, and the
wide trio (60 / 35 / 66.6) is internally consistent, but the two sets imply different aspect ratios
(≈1.83 vs ≈1.75). **Treat 60° as the anchor and expect the true tele end near 3.3°, or calibrate.**
This 5 % discrepancy is larger than the accuracy Follow needs at tele, so it matters.

### 4.2 Zoom position → AOV is not published

Range: `0–0x4000` (16384) [S4]. Which end is wide is not documented; the only example (`Z-Axis:
16384`) is a test-rig state, so **do not assume 0 = wide** (OUTSTANDING, one command each way).

Three plausible curves give wildly different mid-zoom answers:

| Model | f(position) | AOV at p = 8192 |
| --- | --- | --- |
| Linear in focal length | `6.25 + 118.75·p/16384` | **6.3°** |
| Linear in log focal (constant zoom rate) | `6.25·20^(p/16384)` | **14.7°** |
| Linear in AOV | `60 − 56.5·p/16384` | **31.8°** |

A 5× disagreement at mid-zoom. No analytic guess is acceptable.

### 4.3 The conversion Follow actually needs

For a rectilinear lens, with preview width `W` px and horizontal AOV `θ`:

```
f_px = (W/2) / tan(θ/2)
angle to a point at column x = atan((x − W/2) / f_px)
```

At 1080p preview (W = 1920): `f_px ≈ 1663 px` at 60°, and `≈ 31 400 px` at 3.5°. One pixel is
0.0345° at wide and 0.0018° at tele — a 19× change in pixel-to-angle gain across the zoom range. This
is why the old app's fixed gain cannot be ported unchanged.

Practical approach: store a 9-point table `position → AOV` per camera (measured, §10 step 7), interpolate
`f_px` from it, and use `atan` (not a linear pixel-to-angle factor). Re-measure if digital zoom or
Teleconvert is enabled. Lens distortion at the wide end is unmeasured; if edge residuals exceed ~2 %
of frame width, undistort before detection or restrict the framing rule to the centre region.

### 4.4 Traps

- **Digital Zoom** (Off/2×/4×/8×/16×) [S2 p24] changes the effective AOV without changing the
  reported zoom position. Keep it Off, or include it in the calibration key.
- **Teleconvert** (40× in HD, added in 6.1.31) [S5] does the same. Keep it Off.
- The camera outputs **NDI|HX2/HX3**, not full NDI [S2 p7]; preview is compressed, so small targets at
  tele may be soft. That affects detection quality, not the geometry above.

---

## 5. Control session, ACK, sequence, errors, multiple controllers

### 5.1 Replies

S1 documents the VISCA reply set; for device address 1 (`z = 1 + 8 = 9`) [S1]:

| Reply | Bytes | Meaning |
| --- | --- | --- |
| ACK | `90 4y FF` | accepted, `y` = socket 0/1 |
| Completion | `90 5y FF` | executed |
| Syntax error | `90 60 02 FF` | bad format / illegal parameter |
| Buffer full | `90 60 03 FF` | two sockets already in use |
| Canceled | `90 6y 04 FF` | command canceled |
| Not executable | `90 6y 41 FF` | wrong state (standby, menu, etc.) |

`90 50` is ambiguous on its own: it is both "completion on socket 0" and the prefix of every inquiry
reply. Parse by datagram length and payload, not by the first two payload bytes.

### 5.2 Sockets and ordering

Sony's VISCA-IP spec (which BirdDog follows for the header, port and reply codes) defines **two
command buffers ("sockets")** per camera [S6]. A third command sent before one completes can be
rejected with buffer-full. Inquiries and device-setting commands do **not** use a socket and are
executed even when both are busy; their replies preserve order. Command completion messages may
arrive out of order and carry the socket number so the controller can tell which command finished.

That is the single most important flow-control fact for Follow: a 30 Hz stream of large absolute moves
will overrun the camera. Pace absolute moves (start at 5 Hz, measure completion time, then raise), or
use `PTZ Direct` with continuously updated speed and an explicit stop.

### 5.3 Dropped packets and stale sequence numbers

- Transport is UDP; Sony explicitly leaves delivery confirmation/retransmission to the application
  [S6]. VISCA-IP itself has no retransmit, no session and no keepalive.
- A lost command leaves the controller waiting for an ACK that never comes. Time out (100 ms is a
  reasonable start) and move on.
- A lost completion does not mean the move failed. For **absolute** moves, resending the same target
  is idempotent; for **relative/direct** moves it is not. Never blind-retransmit a relative move.
- Sequence numbers are echoed [S1]. A reply whose sequence does not match the outstanding request is
  stale; discard it. There is no session state to invalidate, so sequence mismatch has no other
  consequence. Whether the camera de-duplicates a repeated sequence number is undocumented — assume
  it does not.
- If a command arrives while an absolute move is in progress and a socket is free, the camera will
  accept it; whether it blends, supersedes or queues is undocumented (OUTSTANDING, §10 step 8). Assume
  supersede and design for it.

### 5.4 Can two controllers connect at once?

There is no "connect": UDP 52381 is connectionless, the camera replies to the source address/port,
and there is no authentication, handshake or client reservation. Sony's implementation allows **five
simultaneous controllers** [S6]; BirdDog's documentation does not state a limit for the X4. So:

- **Yes, two controllers can both send commands simultaneously** (protocol fact, INFERENCE for X4
  because BirdDog does not state it).
- They contend for the same two command sockets. Bursts from both produce buffer-full, and whichever
  command lands last wins the lens. The result is not a lock-out; it is jitter and lost moves.
- The 2-socket limit is per camera, not per controller, so one badly paced controller can starve the
  other.

This nuances ADR 0001's "cameras do not tolerate multiple clients": the camera will not refuse a
second controller, it will simply interleave. The one-owner rule is still correct — for arbitration
and loop stability, not because the protocol enforces exclusivity. A stray Companion `birddog-ptz`
connection or a BirdDog keyboard on the same VLAN will fight Follow.

---

## 6. Camera tracking (onboard AI) — turning it off and proving it

### 6.1 Commands

```
Disable  81 0B 07 01 03 FF      (variant 81 0A 11 54 03 FF)
Enable   81 0B 07 01 02 FF
Toggle   81 0B 07 01 10 FF
```

Both variants are listed for the X4 [S1]. There is **no REST endpoint for AI tracking** in the X-series
API 2.1 collection [S4]; BirdUI and the IR remote (F4) are the other ways [S2 p26, p9].

### 6.2 Reading the state

Block inquiry EE, byte index **71** [S1]:

- `0x00` — AI not supported
- `0x02` — tracking ON
- `0x03` — tracking OFF

Adjacent fields worth logging: index 72 (mode 2 = Presenter, 3 = Zone), 75 (bitmask: bit 0 Auto Zoom,
bit 1 Auto Tilt, bit 2 Auto Pan), 76 (target retention), 77 (figure size mode), 79 (start position:
0 current, 1 preset 1), 83 (character position).

### 6.3 The check Follow must run before taking ownership

1. Send `81 0B 07 01 03 FF`; wait for completion.
2. Send EE inquiry; require index 71 == `0x03`. Repeat twice, 250 ms apart — a single sample can be
   taken mid-transition.
3. With no commands sent for 2 s, read pan/tilt twice 1 s apart; require the delta to be within the
   measured noise floor. If the camera moves on its own, tracking or zone tracking is still active.
4. Re-check periodically (e.g. every 10 s) and before every service; firmware 6.3.48 changed tracking
   behaviour [S5], and a volunteer can hit F3 on the remote.

**Zone tracking danger:** Zone mode moves the camera when a person enters a zone even though the
operator did not command a move. If index 72 reads `3` while index 71 reads `0x02`, disable tracking
rather than just switching mode. BirdUI → CamControl → AI Tracking shows the same state to a human.

---

## 7. Latency

Nothing here could be measured with the cameras offline. What is known and what to measure:

| Component | Known | Status |
| --- | --- | --- |
| UDP command → ACK on LAN | expected sub-millisecond on wired 1 GbE; unverified | OUTSTANDING |
| UDP command → first mechanical motion | includes command parse + servo dead time + acceleration ramp; completely unmeasured | OUTSTANDING |
| Absolute move completion (e.g. 10°) | depends on speed code and SpeedByZoom; unmeasured | OUTSTANDING |
| Camera sensor → NDI HX3 encode → network | NDI HX3 certification target **≤ 100 ms glass-to-glass** (~6 frames at 60 fps), GOP 20, keyframe response < 80 ms | VENDOR [S7] |
| NDI receive → decoded frame in ShoresVid | depends on NDI SDK buffering and `2160p` vs `1080p`; unmeasured | OUTSTANDING |
| Total preview latency Follow sees | sum of the above; unmeasured | OUTSTANDING |

Vizrt's own docs put HX3 glass-to-glass "under 100 ms on average" and the certification requirement at
100 ms [S7]. That is a ceiling for the camera+network, not a measurement of this install, and it does
not include ShoresVid's decode queue. Follow must subtract the **total** preview latency or it will
chase a stale image and overshoot.

### 7.1 Measurement procedure (one pass, later)

**A. Command → ACK / completion.**
Run Wireshark on the PC with `udp.port == 52381`. Send 100 absolute moves and 100 inquiries with
known sequence numbers; record `t_send`, `t_ack`, `t_completion`, `t_reply`. Report p50/p95/max. Also
record inter-arrival of replies at 20 Hz polling to find the real ceiling.

**B. Command → first motion.**
This must be optical; network timestamps cannot see the servo.

1. Put a small laser pointer on the camera head (tape, do not force the head), aimed at a wall 3–5 m away.
2. Have the test script light an LED in the camera's field of view at the instant it sends the UDP packet.
3. Film the wall spot and the LED with a phone at 240 fps.
4. Count frames from LED-on to first spot movement; divide by 240. Repeat 10× at speed 5, 15, 24 and at
   wide and tele.

**C. NDI preview latency.**
Display a millisecond stopwatch (phone or PC clock) in the real scene and the NDI feed on a monitor
side by side. Film both at 240 fps; the displayed-time difference is the glass-to-glass latency
including the monitor. Repeat at `1080p59.94` and `2160p`, HX3 and HX2. Optionally burn a receive
timestamp into ShoresVid's frame to separate SDK/decode from display.

What Follow does with it: predict the person's position by `latency` before computing the target, and
cap angular velocity so a full latency of error cannot overshoot the dead zone. Measure before tuning
gains; the old app's gains were tuned for a different camera and a different pipeline.

---

## 8. What REST on TCP 8080 adds — and what must be set by hand

### 8.1 REST coverage (X-series API 2.1) [S4]

Grouped from the vendor collection:

| Area | Endpoints | Reachable over VISCA? |
| --- | --- | --- |
| Device identity | `/about`, `/version`, `/hostname`, `/operationmode` | No (firmware, serial, IP, status) |
| Network | `/EthSetup`, `/WifiSetup`, `/NetworkSetup`, `/NDIDisServer` | No |
| Encoder | `/encodesetup`, `/encodeTransport`, `/secondary_protocol`, `/analogaudiosetup`, `/Genlock_Failover_Source`, `/sil2codec` | No |
| Camera picture | `/birddogexpsetup`, `/birddogwbsetup`, `/birddogpicsetup`, `/birddogcmsetup`, `/birddogadvancesetup` | Mostly yes (duplicated) |
| PTZ | `/birddogptzsetup`, `/birddogptzcontrol`, `/save`, `/recall` | Partly; REST alone exposes X/Y/Z read-back |
| NDI finder | `/NDIGrpName`, `/NDIOffSnSrc`, `/reset`, `/refresh`, `/List` | No |
| Misc | `/videooutputinterface`, `/tally`, `/reboot`, `/restart`, `/ResetSystemDefault`, `/ResetImage` | Tally only; system/network no |
| AI tracking | **none** | VISCA only |

So REST's unique value to ShoresVid is: device identity and firmware, network/Wi-Fi configuration,
encoder and NDI settings, tally state, system restart, and a reliable TCP **position read**
(`/birddogptzcontrol`). It is also a usable fallback absolute-move path. It does **not** replace
VISCA for AI tracking, and it has no block-inquiry equivalent.

Notes:
- No authentication headers appear in any vendor example; assume the API is open on the LAN and
  firewall it accordingly [S3, S4]. Unverified on hardware.
- The collection's example values are from an X1 Ultra. Endpoint availability on X4 is documented by
  the collection title, not per-model.
- HTTP keep-alive and retries make REST attractive for configuration; do not put it in the 60 Hz
  control path until its latency is measured.

### 8.2 Set once by hand (VISCA cannot; some also exist in REST)

| Setting | Where | Why it matters |
| --- | --- | --- |
| Static IP (or DHCP reservation) + fallback | BirdUI → Network (or `/EthSetup`) | Default is `192.168.100.100` / password `birddog` [S2 p29] |
| Hostname / NDI name | BirdUI | Stable source names for Preview |
| Video format & frame rate (e.g. 1080p59.94) | BirdUI → Encoder | Latency and decode cost; 2160p HX3 is heavier |
| NDI group / discovery server | BirdUI | Preview discovery across VLANs |
| **SpeedByZoom = Off** | OSD → P/T/Z only [S2 p24] | Otherwise speed codes are zoom-dependent and unlearnable as constants |
| **Digital Zoom = Off**, Teleconvert Off | OSD [S2 p24] | Otherwise zoom position no longer maps to the optical AOV |
| L/R Set = STD | OSD [S2 p24] | Sign of pan error in image space |
| Auto Inversion | OSD [S2 p26] | Ceiling mount flips tilt direction |
| Image Freeze = Off | OSD [S2 p24] | Freeze during preset recall would stall Follow |
| Clear preset 0 | OSD/preset | If preset 0 is stored the camera recalls it at every boot [S2 p5] |
| AI Tracking = Off | BirdUI or VISCA §6 | Proves Follow is the only thing moving the lens |
| Password change | BirdUI | Default `birddog` [S2 p29] |

Not needed: the `Protocol` OSD setting. The manual states the camera "will always respond to VISCA-IP
and NDI protocols" regardless [S2 p27]. Leave `V_Address = 1`, `V_AddrFix = Off`.

---

## 9. Where the vendor documents disagree

1. **Preset count.** Manual: "Preset Number 255 Presets" [S2 p7]. VISCA reference: `qq = 00–3F`,
   "64 presets supported" [S1]. One of these is wrong; use 0–63 over VISCA and verify whether higher
   numbers exist via REST.
2. **Tilt speed maximum.** `PTZ Direct` says 0–20, `PTZ Absolute` says 01–21, and the datasheet says
   60 °/s [S1][S2]. Three numbers for one axis.
3. **Extended speed encoding.** `81 01 06 11 0V 0V 0W 0W` cannot express 0–255 if each `V` is a single
   hex digit (it yields `0x0V0V`). The document does not say how the value is split across the two
   bytes, and a naive `00 VV` guess is still a guess. Capture one extended command from BirdUI or the
   keyboard before implementing it.
4. **AOV endpoints.** 60° and 3.5° at 6.25/125 mm imply different sensor widths (7.22 vs 7.64 mm);
   ~5 % inconsistency (§4.1).
5. **Absolute positioning firmware.** Release notes say "Support added for absolute positioning" at
   6.1.24 [S5]; the API doc says API 2.1 from 6.1.31 [S4]. Neither says which interface. Check the
   installed firmware and test the command.
6. **Controller limit.** Sony says five controllers [S6]; BirdDog's error table says two sockets [S1].
   These are different resources (clients vs in-flight commands), but BirdDog never explains the
   distinction, and a reader can easily conclude "two controllers".
7. **Block inquiry size.** S1 calls it a "103-byte reply" while defining the payload length as
   excluding the 8-byte header. The datagram is 103 bytes, payload 95. Parsers that read 103 as the
   payload length will be off by 8.
8. **P-series REST speed ranges.** The static API 2.0 doc lists PanSpeed 0–21 / TiltSpeed 0–18
   [S11]; the X-series example returns 24 / 20 [S4]. Do not copy the P-series table.

---

## 10. Runbook: finish the outstanding measurements in one pass

Prerequisites: cameras powered on `192.168.10.0/24`; PC on the same VLAN; firewall allows UDP 52381
both ways; BirdUI reachable on TCP 80; `/about` on 8080 answers. Disable Companion's `birddog-ptz`
connections first (ADR 0001), and turn Camera tracking off.

### Step 1 — find the cameras

```powershell
$ips = 1..254 | ForEach-Object { "192.168.10.$_" }
$pings = $ips | ForEach-Object { [System.Net.NetworkInformation.Ping]::new().SendPingAsync($_, 500) }
[void][System.Threading.Tasks.Task]::WaitAll($pings, 15000)
for ($i = 0; $i -lt $pings.Count; $i++) {
  if ($pings[$i].Status -eq 'RanToCompletion' -and $pings[$i].Result.Status -eq 'Success') {
    $ip = $ips[$i]
    "$ip  " + ((arp -a $ip | Select-String $ip).ToString().Trim())
  }
}
```

Then `GET http://<ip>:8080/about` on each candidate and match `HardwareVersion` = "BirdDog X4 Ultra".
Also check the UniFi client list for BirdDog OUIs if the sweep is empty.

### Step 2 — record firmware and identity

```powershell
Invoke-RestMethod "http://192.168.10.__:8080/about" | ConvertTo-Json
```

Record `FirmwareVersion`, `SerialNumber`, `IPAddress`, `Status`. Abort the absolute-position tests if
firmware < 6.1.24.

### Step 3 — minimal packet helper (PowerShell 5.1-safe)

```powershell
$global:seq = 1
function Send-Visca {
  param(
    [string]$Ip,
    [ValidateSet('set','inq')][string]$Kind,
    [byte[]]$Payload,
    [int]$TimeoutMs = 500
  )
  $type  = if ($Kind -eq 'set') { 0x00 } else { 0x10 }
  $n     = $Payload.Length
  $seq   = $global:seq++
  $bytes = [byte[]](
    0x01, $type,
    (($n -shr 8) -band 0xFF), ($n -band 0xFF),
    (($seq -shr 24) -band 0xFF), (($seq -shr 16) -band 0xFF),
    (($seq -shr 8) -band 0xFF), ($seq -band 0xFF)
  ) + $Payload
  $u = New-Object System.Net.Sockets.UdpClient
  $u.Client.ReceiveTimeout = $TimeoutMs
  try {
    $u.Connect($Ip, 52381)
    [void]$u.Send($bytes, $bytes.Length)
    $ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
    $r  = $u.Receive([ref]$ep)
    [pscustomobject]@{
      Seq  = $seq
      Hex  = (($r | ForEach-Object { $_.ToString('X2') }) -join ' ')
      Time = (Get-Date).ToString('HH:mm:ss.fff')
    }
  } catch {
    [pscustomobject]@{ Seq = $seq; Hex = $null; Time = (Get-Date).ToString('HH:mm:ss.fff') }
  } finally { $u.Close() }
}
```

Example calls:

```powershell
$ip = '192.168.10.__'
# pan/tilt inquiry
Send-Visca $ip 'inq' ([byte[]](0x81,0x09,0x06,0x12,0xFF))
# zoom inquiry
Send-Visca $ip 'inq' ([byte[]](0x81,0x09,0x04,0x47,0xFF))
# block inquiry EE
Send-Visca $ip 'inq' ([byte[]](0x81,0x09,0x7E,0x7E,0xEE,0xFF))
# tracking off
Send-Visca $ip 'set' ([byte[]](0x81,0x0B,0x07,0x01,0x03,0xFF))
# absolute pan code 0x03E8, tilt 0, speeds 10/10
Send-Visca $ip 'set' ([byte[]](0x81,0x01,0x06,0x02,0x0A,0x0A,0x00,0x03,0x0E,0x08,0x00,0x00,0x00,0x00,0xFF))
```

### Step 4 — settle the position space (4 moves)

Send absolute pan/tilt with speeds 10/10, 1.5 s apart, and note the physical direction and the REST
`X-Axis` value after each:

| Test | Pan bytes | Tilt bytes | Discriminates |
| --- | --- | --- | --- |
| 1 | `00 00 00 00` (`0x0000`) | `00 00 00 00` | Is 0 centre or an extreme? |
| 2 | `08 00 00 00` (`0x8000`) | `08 00 00 00` | Is 0x8000 centre (unsigned) or far right/down (signed)? |
| 3 | `04 00 00 00` (`0x4000`) | `04 00 00 00` | Quarter-scale direction and magnitude |
| 4 | `0F 0F 0F 0F` (`0xFFFF`) | `0F 0F 0F 0F` | Extreme code; error `90 60 02` means the value is rejected |

(Remember the nibble encoding: `0x8000` is sent as `08 00 00 00`, not `80 00 00 00`.)

Outcomes: if test 1 goes to the middle, the space is signed; if it goes to the far left (and test 2
to the middle), it is unsigned with `0x8000` centre. Record the sign of tilt (test 3 up or down).

### Step 5 — counts per degree, pan and tilt

Optical method (does not depend on the lens):

1. Print a 360° protractor, tape it flat under the camera, centred on the pan axis.
2. Tape a thin pointer to the rotating head (do not force it).
3. Home the camera, mark 0°.
4. For each code in `0x0000, 0x2000, 0x4000, 0x6000, 0x8000, 0xA000, 0xC000, 0xE000, 0xFFFF`
   (encode each hex digit as its own byte: `0xA000` → `0A 00 00 00`; skip rejected values), command
   pan only at speed 10, wait 2 s, and read the pointer and `GET /birddogptzcontrol`.
5. Repeat for tilt.
6. Fit `angle = a·code + b` by least squares; report residuals. If max residual > 0.5° the mapping is
   non-linear and Follow needs a lookup table, not a slope.

Cross-check with `/birddogptzcontrol`: the slope of angle vs `X-Axis` should equal the slope vs the
VISCA code if both expose the same counter. Record both.

### Step 6 — speed table

For `PTZ Direct` at each speed code (pan 1, 5, 10, 15, 20, 24; tilt 1, 5, 10, 15, 20):

1. Start at a marked angle, send the move for exactly 2000 ms, then stop (`p=q=3`).
2. Measure the angle travelled; °/s = Δangle / 2.000.
3. Repeat with SpeedByZoom Off and On, at zoom positions 0 and 0x4000.

This gives the table Follow needs, and proves whether SpeedByZoom was actually the complication.

### Step 7 — zoom direction and AOV curve

1. Command zoom `0x0000` (`00 00 00 00`), wait, capture a frame; then `0x4000` (`04 00 00 00`), wait,
   capture. Note which is wide.
2. Place the camera at distance `D` ≥ 5 m from a flat wall; put tape marks at the left and right edge
   of the preview at each of 9 zoom positions; measure the visible width `W`.
3. `AOV = 2·atan(W/(2D))`; store `position → AOV` and compute `f_px = (W_px/2)/tan(AOV/2)` for the
   preview resolution actually used.
4. Compare with the three models in §4.2 to see which (if any) fits; prefer the measured table.

### Step 8 — completion time and safe command rate

Send 20 absolute moves of 10° at speed 10, with unique sequence numbers, and record the time from send
to completion (`90 5y FF`). Then send absolute moves at 2, 5, 10, 20 Hz for 10 s and count
`90 60 03` (buffer full) and dropped completions. The highest rate with zero buffer-full is Follow's
ceiling.

### Step 9 — tracking state and motion watch

1. `81 0B 07 01 03 FF`, then EE inquiry; require index 71 = `03` twice.
2. No commands for 10 s; sample pan/tilt every second. Any drift means something else is moving the
   lens (tracking, zone, Companion, keyboard).
3. Repeat after a camera reboot to confirm the setting persists.

### Step 10 — latency

Run §7.1 A/B/C and record p50/p95/max in the table at the top of this file.

---

## 11. Sources

| ID | Source | Used for |
| --- | --- | --- |
| S1 | [BirdDog X4/X4E VISCA over IP Command Reference, Rev. 2026-06-11](https://birddog.tv/x4-series-visca-over-ip-commands) | Header format, commands, ACK/errors, block inquiry EE map, tracking commands |
| S2 | [BirdDog X4 Ultra Manual, April 2026 (PDF)](https://birddog.tv/wp-content/uploads/2024/11/BirdDog-X4-Ultra-Manual.pdf) | Mechanical range, AOV, speed endpoints, OSD settings, defaults, boot preset recall |
| S3 | [Network Ports Required by BirdDog Cameras and Converters](https://desk.birddog.tv/portal/en/kb/articles/network-ports-required-by-birddog-cameras-and-converters) | Ports 80/8080/52381 and NDI ranges |
| S4 | [X-Series Camera API 2.1 (X1/X1 Ultra/MAX/X4 Ultra/X5 Ultra)](https://documenter.getpostman.com/view/29602224/2sAYHxn45i) — collection JSON at `https://documenter.gw.postman.com/api/collections/29602224/2sAYHxn45i?segregateAuth=true&versionTag=latest` | REST endpoints, `/birddogptzcontrol` shape, test-script bounds, firmware floor |
| S5 | [X4 Firmware Release Notes](https://desk.birddog.tv/portal/en/kb/articles/x4-firmware-release-notes) | 6.1.24 absolute positioning, 6.1.31 teleconvert/API, 6.3.48 zoom/tracking changes |
| S6 | [Sony VISCA Command List v2.00 (ILME-FR7), 5-042-055-13](https://pro.sony/s3/2022/09/14131603/VISCA-Command-List-Version-2.00.pdf) | VISCA-IP semantics: 5 controllers, 2 sockets, inquiries don't use sockets, sequence echo, 52381 |
| S7 | [NDI HX3 format docs](https://docs.ndi.video/brand/ndi-formats/understanding-ndi-formats/ndi-hx3) and [NDI certification technical requirements](https://docs.ndi.video/all/developing-with-ndi/ndi-certified/certification-guidelines/technical-requirements) | HX3 ≤ 100 ms glass-to-glass, GOP 20, keyframe < 80 ms |
| S8 | [bitfocus/companion-module-birddog-ptz](https://github.com/bitfocus/companion-module-birddog-ptz) (`constants.js`, `choices.js`) | VISCA position inquiry usage, P100/P200 count scales, evidence that BirdDog per-model scales differ |
| S9 | [X-Series Camera API KB article](https://desk.birddog.tv/portal/en/kb/articles/x-series-camera-api) | Confirms S4 is BirdDog's official X-series API doc |
| S10 | [O4 VISCA over IP Command Reference](https://birddog.tv/o4-visca-over-ip-commands) | Cross-check that the X4 page is not missing per-command "not implemented" notes |
| S11 | [BirdDog RESTful API 2.0 static docs](https://birddog.tv/AV/API/index.html) | P-series speed ranges (0–21 / 0–18) that must not be copied to X4 |
| S12 | [Lumens VC-TR61 RS-232 command set](https://manuals.plus/m/8a8079d13ade3fd7c735c6e9c615a7e91c7c1ec6a7bc83c9fbf3a72e3606fe82) | Concrete 160 counts/° signed mapping (pan ±0x6A40, tilt 0x3840/0xED40) used by another Sony-compatible PTZ, as a contrast to BirdDog's own per-model scales |

### Appendix A — block-inquiry decoder (C#)

```csharp
using System;
using System.Buffers.Binary;

static bool TryReadTracking(ReadOnlySpan<byte> d, uint expectedSeq, out byte status)
{
    status = 0xFF;
    if (d.Length != 103) return false;                       // whole datagram, incl. 8-byte header
    if (d[0] != 0x01 || d[1] != 0x11) return false;          // 0x0111 = reply
    if (BinaryPrimitives.ReadUInt16BigEndian(d.Slice(2, 2)) != 95) return false;
    if (BinaryPrimitives.ReadUInt32BigEndian(d.Slice(4, 4)) != expectedSeq) return false;
    if (d[8] != 0x90 || d[9] != 0x50 || d[10] != 0xEE) return false;
    if (d[100] != 0xA5 || d[101] != 0x5A || d[102] != 0xFF) return false;
    status = d[71];                                           // 0x02 on, 0x03 off, 0x00 unsupported
    return true;
}
```

### Appendix B — what is still unknown, in one list

| # | Unknown | Blocking? |
| --- | --- | --- |
| 1 | Installed firmware and whether absolute moves work | Yes — read `/about`, test one move |
| 2 | Signed vs unsigned position space and where zero is | Yes — 4-move test |
| 3 | Counts per degree for pan and tilt, linearity | Yes — protractor sweep |
| 4 | Speed code → °/s at wide and tele; SpeedByZoom state | Code 10 measured on all three 2026-12-13; SpeedByZoom confirmed Off for the session. Full code mapping still open; not blocking |
| 5 | Zoom position direction and AOV curve | Yes — frame-width sweep |
| 6 | VISCA position-inquiry reply layout | Yes — capture one reply |
| 7 | ACK/completion latency; safe absolute-move rate; buffer-full threshold | Tuning |
| 8 | Command → first motion; NDI preview latency | Tuning |
| 9 | Whether a second in-flight absolute move blends or supersedes | Loop design |
| 10 | Whether two controllers are limited beyond the 2-socket contention | Policy (single owner already decided) |
