# ShoresVid

The Windows control surface for a church livestream: the switcher's Next and Live, the PTZ cameras'
pictures, saved shots, and a camera that follows the speaker — so one volunteer can run a service
with no camera operator. A clean-room C#/.NET implementation; see `docs/adr/`.

Start with [`GLOSSARY.md`](GLOSSARY.md) for the vocabulary and [`docs/adr/`](docs/adr/) for the
decisions. The artifacts so far:

- [`docs/research/`](docs/research/) — VISCA over IP on the BirdDog X4 Ultra, and the perception stack.
- [`docs/calibration/runbook.md`](docs/calibration/runbook.md) and
  [`calibration/schema.md`](calibration/schema.md) — per-camera units and angles, and the file the app
  reads.
- [`tools/ShoresVid.Calibration`](tools/ShoresVid.Calibration/) — the measuring tool.
- [`docs/pilot/runbook.md`](docs/pilot/runbook.md) and
  [`docs/pilot/observation-sheet.md`](docs/pilot/observation-sheet.md) — the Thursday rehearsal and the
  early Sunday, what is observed, and what counts as fit to switch a real Sunday. A plan; not yet run.
- [`prototypes/framing-controller`](prototypes/framing-controller/),
  [`prototypes/operator-screen`](prototypes/operator-screen/) — throwaway prototypes, not the app.
- [`spike/`](spike/) — NDI and pose spikes.

Third-party credits — churchfront-video, the Figtree font and the NDI runtime/SDK — are in
[`NOTICE`](NOTICE).
