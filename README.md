# ShoresVid

The Windows control surface for a church livestream: the switcher's Next and Live, the PTZ cameras'
pictures, saved shots, and a camera that follows the speaker — so one volunteer can run a service
with no camera operator. A clean-room C#/.NET implementation; see `docs/adr/`.

Start with [`GLOSSARY.md`](GLOSSARY.md) for the vocabulary and [`docs/adr/`](docs/adr/) for the
decisions. The artifacts so far:

- [`src/`](src/) and [`tests/`](tests/) — the v1 app scaffold: `ShoresVid.Core` (config, logging,
  shell model, the camera transport), `ShoresVid.App` (Avalonia window) and xunit tests.
- [`docs/camera-transport.md`](docs/camera-transport.md) — the paced VISCA transport, what its tests
  prove offline, and the OUTSTANDING captures that need a camera.
- [`docs/config/`](docs/config/) — the app config schema and a commented example.
- [`docs/distribution/`](docs/distribution/) — packaging, install, autostart, kiosk, updates and the
  NDI licence obligations; `build/pack.ps1`, `install.ps1`, `uninstall.ps1` and `update.ps1`.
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

## Build and run

Requires the .NET 10 SDK on Windows.

```powershell
dotnet build ShoresVid.slnx
dotnet test
```

The app reads `%ProgramData%\ShoresVid\config.json`. Copy the commented example and edit it, or
point at a file elsewhere with `--config`:

```powershell
New-Item -ItemType Directory -Force "$env:ProgramData\ShoresVid" | Out-Null
Copy-Item docs\config\example.json "$env:ProgramData\ShoresVid\config.json"
# Edit the copied file: camera NDI names, switcher input mapping, and the calibration path.
dotnet run --project src\ShoresVid.App -- --config "$env:ProgramData\ShoresVid\config.json"
```

A config error is shown in the window rather than silently defaulted. The schema and every named
error are in [`docs/config/schema.md`](docs/config/schema.md). Logs are rolling files under
`%LocalAppData%\ShoresVid\logs\`.

To run it the way the booth does, build an artifact and install it (see
[`docs/distribution/`](docs/distribution/)):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -WhatIf
```

Kiosk mode is `ui.kiosk: true` in the config or the `--kiosk` flag; it is full screen with no window
chrome, and `Ctrl+Shift+Q` leaves it. Details in
[`docs/distribution/README.md`](docs/distribution/README.md#kiosk).

This build is the shell only: `ShoresVid.Core` carries the camera transport and the NDI preview
engine, but the app starts neither and does not connect to the ATEM, a camera or NDI. Live and Next
say `state unknown — switcher not connected`, and the window lists the configured cameras.

Third-party credits — churchfront-video, the Figtree font and the NDI runtime/SDK — are in
[`NOTICE`](NOTICE).
