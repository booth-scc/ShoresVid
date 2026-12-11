# Rig status

The livestream PC is `192.168.10.101/24`. One call answers "is the rig up?":

```powershell
scripts/rig-status.ps1          # one line per device
scripts/rig-status.ps1 -Json    # machine-readable
```

It checks cameras by ICMP, `http://<ip>:8080` and a VISCA-over-IP position inquiry, the ATEM by
sending one BMDP handshake over UDP `9910` and waiting for a reply (the session is never completed),
Companion by HTTP `:8000` and websocket `:16622`, and the NDI runtime by file path.
It sends nothing that moves a camera: the only VISCA packet is the pan/tilt position inquiry.

## Devices

| Name | Address | Notes |
| --- | --- | --- |
| Cam-1 | `192.168.10.183` | BirdDog X4 Ultra, back left |
| Cam-2S | `192.168.10.137` | Maki Ultra, fixed box camera; never calibrated for movement |
| Cam-3 | `192.168.10.149` | BirdDog X4 Ultra, back wall above the Maki |
| Cam-4 | `192.168.10.136` | BirdDog X4 Ultra, near the stage, far right |
| ATEM | `192.168.10.159` | 1 M/E Constellation HD; tally arrives in Companion over `bmd-atem` |
| Companion | `192.168.10.101:8000` | Stream Deck XL host; websocket on `16622` |
| NDI runtime | `C:\Program Files\NDI\NDI 6 Tools\Runtime\Processing.NDI.Lib.x64.dll` | loaded by P/Invoke, not on `PATH` |

## Ports

- Camera HTTP/API: `:8080` (`/about`, `/birddogptzcontrol`).
- VISCA over IP: **UDP 52381**. There is no lock: a second controller contends for the camera's two
  command sockets and can move the lens. Disable Companion's BirdDog connections before calibrating.
- ATEM control: UDP `9910` (BMDP). The rig check sends one handshake and waits for a reply; it
  sends no command.
- Companion: HTTP `:8000` bound to `192.168.10.101`, websocket `:16622`.

## Companion 4.2 facts

- It has **no REST config API**. `:8000` serves the web UI and `/tablet`; state travels over the
  websocket, and the UI's JavaScript carries the route names. Do not guess `/api/*` endpoints.
- Configuration lives in `%APPDATA%\companion\v4.2\db.sqlite` (plus `-wal`/`-shm`). The running
  instance owns those files: **copy all three before reading**, never write them while Companion runs.
- Exports and recovery archives live under `%APPDATA%\companion\exports\` on this PC. They contain
  plaintext connection secrets and stay out of the repo.

## Before a calibration session

Camera tracking, SpeedByZoom, Digital Zoom, Teleconvert and Image Freeze must be off, and the mount
inversion must match the physical mount. The full script is `docs/calibration/runbook.md`.
