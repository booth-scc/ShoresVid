# Distribution — getting ShoresVid onto the booth PC

This is the packaging and deployment page: what an artifact is, how to build one, install it,
autostart it, run it in kiosk mode, update it, and what the NDI licence requires. Detailed
procedures are in:

- [`install.md`](install.md) — install, autostart and uninstall, including the temporary-folder
  rehearsal used to test them.
- [`updates.md`](updates.md) — the manual update, its backup, and rollback.
- [`ndi-licence.md`](ndi-licence.md) — the NDI redistribution rules and what this pack does.

**Status: the scripts exist and were run on a developer machine into a temporary folder.** No booth
PC has run an install, no elevation has been tested against the real `C:\Program Files`, and there is
no code-signing certificate. Nothing on this page is a claim that a production install happened.

## What an artifact is

`artifacts/<version>/` is the whole deployable folder. It is a self-contained `win-x64`
`dotnet publish` of `ShoresVid.App`, plus:

| Path | What it is |
| --- | --- |
| `ShoresVid.exe` | The app. Self-contained: no .NET runtime needed on the booth PC. |
| `Processing.NDI.Lib.x64.dll` | The NDI 6 runtime, copied in by the pack. |
| `Processing.NDI.Lib.Licenses.txt` | The NDI licence text, next to the DLL. The pack fails without it. |
| `NOTICE` | The project's third-party credits, including NDI, ONNX Runtime/DirectML and the perception models. |
| `Models/` | The two open-mmlab ONNX perception models, their `provenance.json`, `LICENSES.md` and `LICENSE-APACHE-2.0.txt`. The pack verifies each model's SHA-256 against the provenance manifest. No model is downloaded at run time. |
| `onnxruntime.dll`, `onnxruntime_providers_shared.dll`, `DirectML.dll`, `Microsoft.ML.OnnxRuntime.dll` | ONNX Runtime 1.24.4 with the DirectML execution provider and CPU fallback, published from `Microsoft.ML.OnnxRuntime.DirectML` and its `Microsoft.ML.OnnxRuntime.Managed` / `Microsoft.AI.DirectML` dependencies. No runtime is downloaded at run time. |
| `Licenses/` | Runtime licence and notice files: `ONNX-RUNTIME-LICENSE.txt`, `ONNX-RUNTIME-THIRD-PARTY-NOTICES.txt`, `DIRECTML-LICENSE.txt`, `DIRECTML-LICENSE-CODE.txt` and `DIRECTML-THIRD-PARTY-NOTICES.txt`. |
| `templates/config.example.json` | The commented config example. |
| `templates/calibration/cameras.json` | The all-null calibration template, generated from `calibration/cameras.json` with every measured field reset. A calibrated repository still packs. |
| `version.txt` | The SemVer version, one line. |
| `manifest.json` | App name, publisher, version, NDI file version, and `sha256` for every other file. |

The artifact contains no prototypes, tools or spikes, and no `.pdb` files. `version.txt` and
`manifest.json` are what `install.ps1`, `uninstall.ps1` and `update.ps1` read, and what answers
"which build is in the booth".

## Build one

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1 -Version 0.1.1
```

The version defaults to `<Version>` in `src\ShoresVid.App\ShoresVid.App.csproj` and is passed to
`dotnet publish`, so the version in the window, `version.txt` and `manifest.json` agree.

The pack checks before it publishes, and stops if any of these is wrong:

- the NDI DLL is missing anywhere it looks (`-NdiSource`, then `vendor\ndi\`, then
  `C:\Program Files\NDI\NDI 6 Tools\Runtime`); when `-NdiSource` is given it is the only source used;
- `Processing.NDI.Lib.Licenses.txt` is missing from the same folder;
- `NOTICE`, the config example or `calibration/cameras.json` is missing;
- a model in `src\ShoresVid.App\Models` is missing, its SHA-256 disagrees with `provenance.json`,
  its licence is not Apache-2.0, or the licence documents are missing;
- a runtime licence file under `src\ShoresVid.App\Licenses` is missing, or the Core project no longer
  references the pinned `Microsoft.ML.OnnxRuntime.DirectML` 1.24.4 package;
- the calibration template cannot be generated (the source is not the shared shape);
- the finished folder is missing the ONNX Runtime/DirectML files, the `Models/` files or the
  `Licenses/` files, or has anything under `prototypes\`, `tools\` or `spike\`.

The calibration template is **generated**, not copied: the pack keeps each camera's identity and
vendor reference defaults, nulls every measured block, and writes `measuredAt: null`. So packing a
calibrated checkout does not ship a booth calibration, and `install.ps1` still never overwrites an
existing one. `build\tests\pack-shape-validation.ps1` proves the shape check refuses malformed copies
and names the file and the problem; `pack.ps1 -ValidateOnly` runs that preflight without publishing.

`vendor\ndi\` is git-ignored. See [`vendor/ndi/README.md`](../../vendor/ndi/README.md).

## Names

App name `ShoresVid`; publisher `Shores Community Church`; versions are SemVer and appear in the
artifact path. Nothing uses the Churchfront name, logo or bundle id (ADR 0002).

## Install

Install to `C:\Program Files\ShoresVid` from an elevated PowerShell, with the newest artifact:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -WhatIf
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -Autostart
```

`config.json` and `calibration/cameras.json` are created **only when they do not already exist**, so a
booth config is never overwritten by a reinstall. Nothing is registered silently: no service, no
registry value, no scheduled task. Autostart is opt-in and is one per-user Startup shortcut.
[`install.md`](install.md) has the full behaviour and the `-Root` rehearsal.

## Autostart

`-Autostart` creates `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\ShoresVid.lnk`. To turn
it off by hand, delete that shortcut (Task Manager → Startup apps also lists it). `uninstall.ps1`
removes it if the install record says the installer created it.

Autostart starts the app exactly as a person would: whatever `config.json` says, including
`ui.kiosk`. It does not add `--kiosk` behind your back.

## Kiosk

Kiosk mode is requested by the config key `ui.kiosk` (already in the schema; see
[`docs/config/schema.md`](../config/schema.md)) or by the `--kiosk` command-line flag. `--monitor <n>`
(1-based) chooses the operator monitor on a multi-screen booth; an invalid number is a logged error
and exit code 2. The window starts full screen with no window chrome and logs:

```
kiosk.enabled: Kiosk mode: full screen with no window chrome exit-gesture="Ctrl+Shift+Q" monitor=<n>
```

`monitor` is the requested 1-based number, or `null` when `--monitor` was not given. The number counts
Avalonia's screens; that order has not been confirmed against Windows Display settings on the booth PC.

**Exit key: `Ctrl+Shift+Q`.** It closes ShoresVid through the same shutdown path as the close button
and logs `kiosk.exit`. Tell the volunteer this before the first kiosk Sunday.

Kiosk changes presentation only. It does not disable the actuation guard or any other safety stop —
they run on the same shutdown path either way. The screen keeps reading the switcher and the camera
links while kiosk is on; the exit key closes the window through the normal shutdown path.

One honest limitation: if `config.json` fails to load, the config's `ui.kiosk` cannot be read, so
the error window appears normal unless `--kiosk` was passed. The monitor is chosen with
`--monitor <n>`; it is not a config key, and it has not been exercised on the booth PC's displays.

## Network ports

ShoresVid is on the same VLAN as the ATEM and the cameras. These are the ports the app needs;
none of them has been measured at the booth yet.

| Traffic | Port | Direction | Source of the number |
| --- | --- | --- | --- |
| ATEM switcher control | UDP **9910** | Out from the PC to the switcher | ATEM control port, from the config example; the screen's reader uses it for the handshake and Live/Next only, and never transitions. |
| VISCA over IP (each BirdDog X4 Ultra) | UDP **52381** | Out from the PC to the camera; replies come back to the source port | BirdDog/Sony VISCA-IP, `docs/research/birddog-x4-visca.md`; the probe got no replies on the church network. |
| NDI discovery | UDP **5353** (mDNS multicast `224.0.0.251` / `ff02::fb`) | Both ways on the LAN | NDI documentation; the preview engine runs discovery for the configured `ndiName`s. |
| NDI discovery server, if one is used | TCP **5959** | Out from the PC to the server | NDI documentation. |
| NDI receive | TCP **5960–5990** (the sender chooses; the receiver connects out) | Out from the PC to the camera | NDI documentation; BirdDog's port list. |

Windows Firewall: allow the app outbound on these ports. No inbound rule is needed on the booth PC,
because the app only receives NDI on connections it opens. The exact NDI range should be confirmed
from the NDI 6 tools on the booth PC, not assumed.

## Updates

v1 is a **manual pull**: a person with the artifact folder runs `build\update.ps1`. It backs the
current folder up, refuses while the app is running (unless `-StopApp`), swaps the folder, and is
idempotent. See [`updates.md`](updates.md) for why there is no silent auto-update, what a failed
update leaves behind, and the two rollback routes.

## Which build is in the booth

The window's first line is `ShoresVid <version>`. On disk, `version.txt` and
`manifest.json.version` in the install folder say the same; `manifest.json.builtAtUtc` and
`manifest.json.ndi.fileVersion` say when and against which NDI runtime.

## Not verified — say so plainly

- **No code-signing certificate.** The exe is unsigned, so SmartScreen will warn on a downloaded
  copy ("Windows protected your PC"). A locally built artifact copied on a USB stick has no
  Mark-of-the-Web and normally does not warn, but that is not a signature.
- **The installer has never been run on the booth PC**, and never against the real
  `C:\Program Files` or `%ProgramData%` on this machine: all testing used `-Root`/`-DataRoot` under a
  temporary folder, and `%ProgramData%\ShoresVid` was not created.
- **The ports table is documentation, not measurement.** No ATEM, camera or NDI traffic has been
  sent by this build.
- **Kiosk monitor placement** uses `--monitor <n>`; it has not been run against the booth PC's
  displays, and an invalid number exits 2.
- **No silent auto-update**, by design. See [`updates.md`](updates.md).
- **No Start Menu shortcut and no installer `.exe`.** "Installer" here is `install.ps1`; this is not
  an MSI or an Inno Setup package.
