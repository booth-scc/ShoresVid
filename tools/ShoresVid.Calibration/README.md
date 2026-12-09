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
arithmetic on synthetic read-backs, the dry-run plan, and the committed JSON's contract keys.

## Usage

```text
ShoresVid.Calibration [options]

  --dry-run                  Print the exact packets the run would send. Sends nothing.
  --init                     Write the skeleton calibration file and exit.
  --camera <id[,id]>         Cameras to run. Default: the three X4s.
  --out <path>               Default: calibration/cameras.json at the repo root.
  --space signed|unsigned    Position space. Default: signed, or ask in an interactive run.
  --angles operator|range    Counts-per-degree source. Default: operator if interactive, else range.
  --non-interactive          Never prompt. Implies range and no HFOV/speed capture.
  --timeout <ms>             Inquiry reply timeout (default 300).
  --attempts <n>             Retries per unanswered datagram (default 3).
```

`--dry-run` is the review artefact: it prints every datagram with its step label and says that no
packets were sent. It uses the same builders as the live run.

`--init` writes the skeleton: one entry per camera, every measured field `null`, and
`referenceDefaults` present and labelled as vendor numbers, not measurements.

## What a live run does

1. Probes ICMP and TCP 8080 `/about`, recording firmware before touching VISCA.
2. Reads the home position.
3. Asks mount position/inversion and settles signed vs unsigned position space with the
   0x0000/0x8000 probe.
4. Drives to the end stops, then sweeps nine pan and nine tilt points, reading a protractor angle at
   each. Fits counts-per-degree by least squares and reports residuals; `linearAtExtremes` is false
   above 0.5°.
5. Sweeps nine zoom positions, converting measured width/distance into horizontal angle of view.
6. Times ~60° moves at speed code 10 at wide and tele for pan and tilt.
7. Polls position every 10 ms after a small move for command-to-motion (a lower bound), and commands
   five positions for absolute-position accuracy.

On a failure it prints the ICMP/TCP/VISCA evidence and a diagnosis, writes nothing for that camera,
and continues with the others. Exit code is 1 if any selected camera failed.

## Deliberate limitations

- `commandToMotion` is measured by position polling, not optically: it is a lower bound with
  resolution = poll interval + inquiry round trip. The optical LED/240 fps method stays in the
  research runbook.
- Speed is averaged over a move timed send-to-completion, so it includes acceleration and command
  latency; `speed.method` says so.
- `--angles range` assumes the encoder is linear over the vendor mechanical range and is labelled
  as such. It is a fallback, not the documented operator method.
- Lens distortion is not modelled; Follow restricts framing to the centre region if the measured
  edge residual is large.
- The tool does not measure NDI preview latency. That is a separate perception-pipeline measurement.
