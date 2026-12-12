# ShoresVid.Calibration

A .NET 10 console tool that measures one BirdDog X4 Ultra at a time and writes the numbers into
[`calibration/cameras.json`](../../calibration/cameras.json). It speaks VISCA over IP on UDP 52381:
8-byte header, 32-bit sequence number echoed by the camera, absolute pan/tilt and zoom, and the
position inquiries `81 09 06 12` / `81 09 04 47`.

The measurement protocol and its limits are in
[`docs/research/birddog-x4-visca.md`](../../docs/research/birddog-x4-visca.md). The schema is in
[`calibration/schema.md`](../../calibration/schema.md); the powered-session script is in
[`docs/calibration/runbook.md`](../../docs/calibration/runbook.md).

## Build and test

```powershell
dotnet build tools/ShoresVid.Calibration/ShoresVid.Calibration.csproj
dotnet test  tools/ShoresVid.Calibration/tests/ShoresVid.Calibration.Tests.csproj
```

The test project sits beside the console project (not at the repository root) so the tool is
self-contained. It covers packet construction, the header and sequence echo, ACK/completion/inquiry/
error reply parsing, stale and malformed replies, session retries, the counts-per-degree/HFOV/speed
arithmetic on synthetic read-backs, the dry-run plan, and the committed JSON's contract keys. The
whole live measurement path is also run against an in-process simulated camera: that test parses the
dry run's printed datagrams and asserts the live run sends exactly those, for the same assumed answers,
and that no socket is opened.

## Usage

```text
ShoresVid.Calibration [options]

  --dry-run                  Print the packet plan a live run would send. Sends nothing.
  --camera <id[,id]>         Cameras to run. Default: the three X4s.
  --out <path>               Default: calibration/cameras.json at the repo root.
  --space signed|unsigned    Position space. Default: signed, or ask in an interactive run.
  --angles operator|range    Counts-per-degree source. Default: operator if interactive, else range.
  --non-interactive          Never prompt. Implies range; HFOV capture is skipped.
  --wide-end low|high        Assume which end of the zoom is wide, so a non-interactive run can time
                             speed. Unverified: zoom.wideEnd stays null and speed.method records it.
  --timeout <ms>             Inquiry reply timeout (default 300).
  --attempts <n>             Retries per unanswered datagram (default 3).
```

`--dry-run` is the review artefact: it prints every datagram of the plan with its step label and says
that no packets were sent. It uses the **same plan builder** the live run uses, with the assumed
read-backs printed at the top. Those packets are what a live run would send if the camera's answers
matched the assumptions — the live run branches on the endpoint read-backs and on the operator's
position-space answer, so a camera that answers differently produces a different prefix. After every
move the live run also polls the position until the head has stopped (see below); those settle
inquiries are not part of the plan, so the live sequence numbers continue past the printed ones. The
steps whose targets depend on the counts-per-degree fit (speed, latency, accuracy) are printed from
the same builders the runner uses, separately, because they cannot exist before the fit.

The calibration file is created by the first successful run. There is no skeleton writer: the file on
disk is the record, and the tool never overwrites a field it did not measure (see below).

## What a live run does

1. Probes ICMP and TCP 8080 `/about`, recording firmware before touching VISCA.
2. Reads the home position.
3. Probes `0x0000/0x0000` and `0x8000/0x8000` and settles signed vs unsigned position space with the
   operator's answer.
4. Drives to both end stops and the midpoint, and reads the clamped travel.
5. Sweeps nine pan and nine tilt points across 80 % of that measured travel, reading a protractor
   angle at each. Fits counts-per-degree by least squares and reports residuals;
   `linearAtExtremes` is false above 0.5°.
6. Sweeps nine zoom positions, converting measured width/distance into horizontal angle of view.
7. Times an absolute move of at least 20° at speed code 10 at wide and tele for pan and tilt,
   polling the position until it first moves and then until it stops, and derives the rate from
   the observed change over the observed window.
8. Polls position every 10 ms after a small move and records a command-to-motion **lower bound**, then
   commands five positions for absolute-position accuracy.

Every pan, tilt and zoom move is confirmed by reading the position inquiries until they are
unchanged (three reads, at least 2 s, 60 s cap), not by trusting the completion reply. Firmware
6.2.04 acknowledges a move but does not send a dependable completion while the head travels, and a
full-speed pan at speed code 10 takes about 20 s: a short fixed delay reads the position the head is
still leaving, which is how the first end-stop run produced a collapsed range.

Steps 1–6 are the plan `--dry-run` prints. `status` becomes `calibrated` only when every measured
block is populated *and* an optical command-to-motion figure has been recorded; a tool-only run leaves
`partial`, because the tool cannot measure that delay. A re-run only fills fields it measured: a
hand-typed `commandToMotion` and any measured field the run did not retest (for example speed in a
non-interactive run) are carried forward unchanged, with the method text that describes them.

On a failure it prints the ICMP/TCP/VISCA evidence and a diagnosis, writes nothing for that camera,
and continues with the others. Exit code is 1 if any selected camera failed.

## Deliberate limitations

- `latencyMs.commandToMotion` stays **null**: the tool cannot see the servo. Position polling writes
  `latencyMs.positionPollLowerBoundMs` instead, with `resolution = poll interval + inquiry round
  trip` stated in `commandToMotionMethod`. Only the optical LED/240 fps method in the research
  runbook can fill the real figure, and then `commandToMotion` is typed in by hand.
- Speed is averaged over a move of at least 20° that lasts at least 300 ms, timed from the first
  observed motion to the last position change by polling, then derived from the read-backs either
  side. Command latency and the final settle are excluded. A shorter move measures the poll, not the
  servo, so it is discarded and the field stays null; `speed.method` says how it was taken.
- `--angles range` assumes the encoder is linear over the vendor mechanical range and is labelled
  as such. It leaves `linearAtExtremes` and `samples` **null**: it has no operator readings, so it
  must not claim that linearity was tested. It is a fallback, not the documented operator method.
- The completion reply is not a move-finished signal on this camera; the settle polls are position
  inquiries, so a live log shows more datagrams than the printed plan. The plan's payloads are still
  sent in order.
- The position-reply layout is spec-derived and not vendor-documented
  ([research §2.2](../../docs/research/birddog-x4-visca.md)). An unexpected reply shape fails loudly;
  capture one reply and pin the layout before trusting a result.
- Lens distortion is not modelled; Follow restricts framing to the centre region if the measured
  edge residual is large.
- The tool does not measure NDI preview latency. That is a separate perception-pipeline measurement.
