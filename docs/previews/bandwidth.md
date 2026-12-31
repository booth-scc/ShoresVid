# Preview bandwidth budget

Four Cameras on one 1 GbE link, each Picture arriving from the Camera's NDI **Preview** (never
from the switcher), plus the stream's own traffic. Every number below is labelled:

- **measured** — taken on the livestream PC on 2026-12-08, recorded in
  [`docs/research/follow-perception.md`](../research/follow-perception.md) §1;
- **vendor-documented** — from NDI's published bandwidth tables (links at the end);
- **estimate** — arithmetic from the other two, not measured.

The research machine had no BirdDog cameras on the network. Its measured stream came from a
1080p full-NDI sender (ProPresenter on the Mac mini) with `bandwidth=lowest`. So the 640×360
geometry is measured, but it is **not yet a measurement of the BirdDog install**; see
"What to capture when a camera is up".

## What the module asks NDI for

`PreviewEngine` opens every receiver with:

| Setting | Value | Why |
| --- | --- | --- |
| bandwidth | `previews.bandwidth` from `config.json`, `0` in the example | `0` asks for the proxy; `100` asks for the full stream |
| colour format | `BGRX_BGRA` | measured to arrive as BGRA on this runtime |
| video fields | not allowed | progressive frames only; halves the copy |
| receiver name | `ShoresVid <camera id> preview` | identifies the receiver in NDI diagnostics |

Each Camera's source is the exact `cameras[].ndiName`. There is one receiver per Camera, opened
when its Preview starts and destroyed when it stops. Each receiver also feeds a bounded
latest-frame tap (`PreviewFrameTap`) with a copy of at most one frame, so a following Camera's
perception reads the same 640×360 Preview without opening a second receiver; the tile keeps its own
pooled frame. That extra copy is at most 0.88 MiB per received frame (~26 MiB/s per Camera at 30 fps
— **estimate** from the measured geometry); Cameras that are not following run no inference on it.

When a session that opened the runtime shuts down, the receivers and discovery are destroyed on a
bounded-wait thread and the app then exits the process after its safety stops and log flush. The
spike saw the process hang *after* `NDIlib_recv_destroy`/`NDIlib_find_destroy` returned, so a clean
teardown is not treated as proof that the process can exit by itself (research §1).

## The four-preview budget

At `bandwidth=lowest` the proxy is 640×360 BGRA at 25/30 fps regardless of the Camera's video
format. The budget for four previews:

| Line | Per preview | Four previews | Label |
| --- | ---: | ---: | --- |
| HX3 proxy network rate (640×360 25/30p) | ≤ 3.00 Mbps | ≤ 12 Mbps | **vendor-documented** (HX3 table, all source resolutions) |
| Receive CPU, 30 fps | 1.1 % of one core | ~ 4.4 % of one core | **measured** (1080p full-NDI sender, `lowest`) |
| Unpacked buffer traffic | 0.88 MiB/frame × 30 fps ≈ 26 MiB/s | ≈ 106 MiB/s | **measured** geometry, arithmetic |
| Capture-call wait | 33.4 ms p50 / 36.6 ms p95 | the same per receiver | **measured** |
| Discovery, once at startup | 206–320 ms for the whole list | — | **measured** |

The 12 Mbps line is the sum of the vendor's per-source ceiling, not a network measurement: the
spike measured buffer sizes and CPU, not link throughput. On a 1 GbE link that is 1.2 % of the
link, so previews alone leave ~98.8 % headroom.

Resolution does **not** change this line while the Camera is in HX3: the proxy is 640×360 25/30p
at ≤ 3 Mbps for 1080i, 1080p60 and 2160p alike (vendor-documented).

## The stream's separate budget

The service stream is not part of the preview path. It leaves from the switcher's encoder; the
preview receivers only read the Cameras. If the program feed also crosses this PC as NDI, or the
service encoder shares this NIC, budget it as a separate line:

| Traffic | Rate | Label |
| --- | ---: | --- |
| Full-NDI 1080p60 program (SpeedHQ2 8-bit 4:2:2) | 132.14 Mbps reference maximum; NDI's own guidance says "up to 150 Mbps per 1080p60 stream" | **vendor-documented** |
| Full-NDI 2160p60 program | 249.99 Mbps reference maximum | **vendor-documented** |
| HX3 1080p60 full stream (if `bandwidth=highest`) | 62.00 Mbps | **vendor-documented** |
| HX3 2160p60 full stream | 110.00 Mbps | **vendor-documented** |
| Service stream to the internet, 1080p60 | 4.5–6 Mbps | **estimate** — read the ATEM's configured rate; nothing in this repo measures it |

Combined, worst realistic case with the Cameras in HX3 and the program as full-NDI 1080p60 on the
same link:

| Line | Mbps |
| --- | ---: |
| Four HX3 previews | 12 |
| Full-NDI 1080p60 program | 150 |
| Service stream | 6 |
| **Total** | **168** |

168 Mbps is ~17 % of a nominal 1000 Mbps link (a ~940 Mbps usable figure is an estimate after
Ethernet/IP overhead), leaving **~82 % headroom**. Replacing the program with full-NDI 2160p60
raises the total to ~268 Mbps, still ~29 % used. The link is not the constraint for previews.

## What changes at 2160p

| Case | Preview cost | Label |
| --- | --- | --- |
| HX3 Camera set to 2160p60, preview at `bandwidth=lowest` | unchanged: 640×360, ≤ 3 Mbps per preview | **vendor-documented** |
| HX3 Camera pulled at `bandwidth=highest` | up to 110 Mbps per Camera; four = 440 Mbps | **vendor-documented** + arithmetic |
| Full-NDI 2160p60 pulled at `highest` | 249.99 Mbps per Camera; four ≈ 1.0 Gbps — saturates the link on its own | **vendor-documented** + arithmetic |
| CPU for a 4K BGRA frame instead of the proxy | ~4× the measured 6.7 % at 1080p `highest` ≈ 27 % of one core **per preview**, ~100 % of a core for four | **estimate** |
| Buffer traffic at 4K BGRA | ~32 MiB/frame ≈ 950 MiB/s per stream at 30 fps | **estimate** from geometry |

Conclusion: leave `previews.bandwidth` at `0`. A 2160p Camera setting is free for previews; asking
for the full 2160p stream is not.

## What changes if a preview falls back to full NDI

Two different fallbacks, with very different costs:

1. **A full-NDI sender at `bandwidth=lowest`** still delivers a 640×360 proxy, but the reference
   proxy for full NDI (SpeedHQ2) is **65.83 Mbps at 640×360 60p** (vendor-documented); at 30p the
   rate is roughly half that (**estimate ~33 Mbps per preview**). Four previews would be ~132 Mbps
   instead of 12 Mbps. This is the path the research measured on ProPresenter — geometry and CPU
   are known, network rate was not.
2. **A full 1080p60 stream at `bandwidth=highest`** costs 132.14 Mbps per preview
   (vendor-documented; measured receive CPU 6.7 % of one core and ~242 MiB/s of buffer traffic per
   stream). Four previews plus a 150 Mbps program and the service stream total ~685 Mbps —
   under 1 GbE, but with only ~27 % headroom, ~27 % of a core spent copying, and ~968 MiB/s of
   buffer traffic.

The module can copy full frames, but the budget only supports using that for the one Camera being
Followed if pose accuracy at 640×360 fails (research §6 puts that at ~0.3° keypoint jitter); the
other three stay proxies.

## CPU and memory summary for four HX3 previews

| Resource | Value | Label |
| --- | ---: | --- |
| Receive CPU | ~4.4 % of one core | **measured** (1.1 % × 4) |
| Unpacked buffer copies | ~106 MiB/s | **estimate** from the measured 0.88 MiB/frame |
| Pooled frame memory in flight | one frame per active Preview, plus one bounded tap frame and one held by the consumer: 0.88 MiB each at 640×360 BGRA | **measured** geometry |
| Latest-frame tap copy | ≤ 0.88 MiB per frame ≈ 26 MiB/s per active Preview at 30 fps | **estimate** from the measured geometry |
| Discovery | one finder, 206–320 ms at startup | **measured** |

This leaves the GPU free for Follow's 5.0 ms p50 / 5.7 ms p95 per-camera frame (research §2) and
does not compete with the service stream for CPU.

## Licence and redistribution

- Ship `Processing.NDI.Lib.x64.dll` **inside the application folder only**, next to
  `Processing.NDI.Lib.Licenses.txt`, and do not install it into the system path or ship NDI Tools.
- Link to <https://ndi.video> wherever NDI is selected and in the documentation, and carry the
  line "NDI® is a registered trademark of Vizrt NDI AB".
- H.264/H.265 patent licensing is the application's responsibility if ShoresVid ever encodes. It
  only receives today; the NDI runtime decodes HX.
- Full terms: [NDI SDK licensing](https://docs.ndi.video/all/developing-with-ndi/sdk/licensing)
  and [software distribution](https://docs.ndi.video/all/developing-with-ndi/sdk/software-distribution).

`build/pack.ps1` copies both files into the artifact and **fails** if either is missing, so a packed
application folder always carries the runtime and the licence text. A source checkout still builds
and runs without NDI installed: the module reports `Preview unavailable — NDI runtime not found`,
and the tiles say so rather than crash. The pack, not the source tree, is what guarantees the two
files are beside `ShoresVid.exe`.

## What to capture when a camera is up

The four measurements research §6 left open, now with the module in place:

1. **Per-Camera proxy geometry and rate.** Point one receiver at a BirdDog with
   `bandwidth=lowest`, then `highest`; record `xres/yres/FourCC/stride/fps` and the switch's port
   counter. This replaces the 12 Mbps derivation with a measured four-preview figure.
2. **HX3 glass-to-glass on this LAN** (research expects 80–100 ms).
3. **VISCA-IP command-to-motion** (~2° relative pan, then the first frame where the picture moves).
4. **Pose accuracy at 640×360** for the Camera that will Follow; if proxy jitter exceeds ~0.3°,
   escalate only that Camera's bandwidth and re-run this budget.

Record the result in the pilot observation sheet, not in this file, so the budget keeps its
provenance.

## Sources

- NDI bandwidth overview (1 GbE, "up to 150 Mbps per 1080p60 stream"):
  <https://docs.ndi.video/all/getting-started/white-paper/bandwidth>
- Full NDI SpeedHQ2 reference table (1080p60 132.14 Mbps, 2160p60 249.99 Mbps, 640×360 60p proxy
  65.83 Mbps):
  <https://docs.ndi.video/all/getting-started/white-paper/bandwidth/ndi-high-bandwidth-based-on-speedhq2-8bit-4-2-2>
- NDI HX3 table (proxy 640×360 25/30p ≤ 3.00 Mbps at every source resolution):
  <https://docs.ndi.video/all/getting-started/white-paper/bandwidth/ndi-hx3-h.264-8bit-4-2-0>
- Measured geometry, CPU, buffer traffic and teardown hang:
  [`docs/research/follow-perception.md`](../research/follow-perception.md) §1
- Receiver parameters (`bandwidth`, `colour`): <https://docs.ndi.video/all/developing-with-ndi/sdk/ndi-recv>
