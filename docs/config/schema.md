# App config — `config.json`

The app reads one JSON file. The default location is `%ProgramData%\ShoresVid\config.json`;
`--config <path>` reads a file somewhere else. A commented, fully populated example is
[`example.json`](example.json).

Loading is strict. Every field below is required unless the table says otherwise, and a missing
or invalid required field is a named error — the app never substitutes a default. Unknown keys
are ignored, so the file can carry notes (the example's `_comments`) and fields a later ticket
adds. A `null` shot count means "not yet saved", never zero or "about right".

## Top level

| Key | Type | Required | Meaning |
| --- | --- | --- | --- |
| `schemaVersion` | integer | yes | `1`. Any other value is rejected. |
| `switcher` | object | yes | The ATEM. See below. |
| `cameras` | array | yes | At least one camera. Ids and switcher inputs must be unique. |
| `calibrationFile` | string | yes | The per-camera calibration file. See "Path resolution". |
| `shots` | array | yes | May be empty. Each entry names a saved framing of a Camera. |
| `previews` | object | yes | NDI preview settings. |
| `ui` | object | yes | Window settings. |
| `logging` | object | yes | Log level. |

## `switcher`

| Key | Type | Meaning |
| --- | --- | --- |
| `host` | string | IPv4/IPv6 literal or DNS name. `192.168.10.159` is the documented booth switcher; the ATEM control port is `9910`. |
| `port` | integer | 1–65535. |

Host syntax is checked offline; no DNS lookup happens at load. The operator screen starts the ATEM
reader from these values at launch.

## `cameras[]`

| Key | Type | Meaning |
| --- | --- | --- |
| `id` | string | Stable id: `cam-1`, `cam-2s`, `cam-3`, `cam-4` in the booth. Shots and logs refer to it. |
| `name` | string | Operator-facing name, e.g. `Cam-2S Maki`. |
| `model` | string | `BirdDog X4 Ultra` or `Maki Ultra` today. |
| `host` | string | Camera address, IP literal or DNS name. |
| `kind` | string | `ptz` or `fixed`. Only the Maki is `fixed`; fixed sources have no shots. |
| `switcherInput` | integer | Positive ATEM input number. Unique across cameras; maps the camera to its switcher source (G9 in [`docs/companion/gaps.md`](../companion/gaps.md)). |
| `ndiName` | string | NDI source name, used by the Preview later. Must be the name NDI discovery reports. |

The four ids, hosts and the expected input mapping come from
[`calibration/cameras.json`](../../calibration/cameras.json) and
[`docs/companion/camera-button-inventory.md`](../companion/camera-button-inventory.md). The
input mapping is **expected, not confirmed** — confirm it at the switcher before relying on it.

## `calibrationFile`

A path to `calibration/cameras.json` in the shared shape documented in
[`calibration/schema.md`](../../calibration/schema.md). The app validates that the file
exists, parses as JSON, has `schemaVersion: 1` and a `cameras` array. At session start,
`OperatorSession` loads the measurements through Core's `CalibrationSet` and injects that set into
`CameraCommandService` for guarded Follow travel checks and into the Follow runtime the Follow
panel drives; a load failure (missing after validation, unreadable or malformed) logs
`calibration.load.failed` with structured `path` and `reason` fields and leaves guarded steering
and Follow refusing for want of calibration. The loader never substitutes reference defaults for a
missing field: the Follow panel refuses a Camera whose calibration cannot drive it and names every
missing field, and any geometry that rests on ADR 0005's declared estimate is labelled
**estimated** on the screen.

**Path resolution.** An absolute path is used as written. A relative path is resolved against the
directory containing the config file, so `"calibration/cameras.json"` next to
`%ProgramData%\ShoresVid\config.json` means `%ProgramData%\ShoresVid\calibration\cameras.json`.

## `shots[]`

| Key | Type | Required | Meaning |
| --- | --- | --- | --- |
| `id` | string | yes | Unique shot id. |
| `cameraId` | string | yes | Must name a configured camera whose `kind` is `ptz`. |
| `name` | string | yes | Operator-facing name, e.g. `Waist – centre`. |
| `panCounts` | integer \| null | yes* | Raw VISCA pan count; `null` = not saved yet. |
| `tiltCounts` | integer \| null | yes* | Raw VISCA tilt count; `null` = not saved yet. |
| `zoomCounts` | integer \| null | yes* | Raw VISCA zoom count; `null` = not saved yet. |
| `size` | string | no | Optional Shot size: `full`, `waist` or `close`. Absent means no declared size. |

\* The key may be omitted; omission and `null` both mean "not yet saved". A shot with any null
count is not a complete framing. No example shot carries numbers: none has been measured, and a
fabricated count would be a false calibration claim. A config whose shots omit `size` loads exactly
as it did before the key existed. An invalid `size` value is rejected with the named error
`config.shot.size-invalid`.

The operator screen can append a shot to this array with its `Save shot` control. It offers an
optional Shot size (`full`, `waist`, `close`) that defaults to unset; a selected size is written as
`size` with the Shot, and an unset choice writes no `size` key. It writes the Camera on Next's
current reported counts, refuses a blank or duplicate name, and replaces the file atomically so
every other field stays as it was. The guard learns the saved Shot immediately and the running
Follow runtime reads the guard's reloaded list, so a saved size retargets Follow on a later manual
zoom; a nearest Shot without a declared size keeps Follow's current Shot size and says
**unchanged**. That is the only write the app makes to `config.json`; it is a config edit, not a
camera command.

## `previews`

| Key | Type | Meaning |
| --- | --- | --- |
| `bandwidth` | integer | NDI receive bandwidth, 0 (lowest) to 100 (highest). The Follow research uses `0` for the proxy stream. |

## `ui`

| Key | Type | Meaning |
| --- | --- | --- |
| `kiosk` | boolean | Kiosk mode is **enforced**: `true` starts the window full screen with no window chrome, and `Ctrl+Shift+Q` leaves it. `--kiosk` also requests it, and `--monitor <n>` (a CLI flag, not a key here) picks the attached monitor; a malformed value or a number that names no monitor exits 2. |

## `logging`

| Key | Type | Meaning |
| --- | --- | --- |
| `level` | string | `Debug`, `Information`, `Warning` or `Error`, case-insensitive. |

The log is a rolling file under `%LocalAppData%\ShoresVid\logs\`, named
`shoresvid-yyyy-MM-dd.log` by UTC date with `shoresvid-yyyy-MM-dd.N.log` when one file reaches
50 MB. Files older than 7 days are deleted, and the folder is kept at or below 50 MB by deleting
the oldest files. Debug builds also write the same lines to the console. The first line records
the app version, config path, OS and .NET version; later lines carry structured `key=value`
fields so actuation decisions can be logged without prose parsing.

If the config cannot be loaded, there is no configured level, so logging starts at `Information`
and each config error is written at `Error` before the window opens. That is a logging fallback,
not a config fallback: the app still refuses to run from the bad file.

## Startup and errors

1. `--config` is parsed; it is the only option. Unknown options and a missing or repeated
   `--config` are errors.
2. With no `--config`, the app checks that `%ProgramData%\ShoresVid` is writable with a real
   probe file. If it is not, the app fails with that path and the fix (grant write access, or pass
   `--config`). It does not fall back to another folder.
3. The file is read and validated. Errors are collected, written to the log, and shown in the
   operator screen's config banner; nothing is actuated from an invalid file.

| Code | Cause |
| --- | --- |
| `config.file-missing` | The config path does not exist. |
| `config.file-unreadable` | The file exists but cannot be read. |
| `config.json-invalid` | The file is not JSON, or is JSON `null`. |
| `config.schema-version` | `schemaVersion` is missing or not `1`. |
| `config.field-missing` | A required field or section is absent/empty; the message names its JSON path. |
| `config.field-invalid` | A section has the wrong shape, e.g. `cameras` is empty. |
| `config.switcher.host-invalid` | `switcher.host` is not an IP literal or DNS name. |
| `config.switcher.port-invalid` | `switcher.port` is outside 1–65535. |
| `config.camera.id-duplicate` | Two cameras share an `id`. |
| `config.camera.kind-invalid` | `kind` is not `ptz` or `fixed`. |
| `config.camera.host-invalid` | A camera `host` is not an IP literal or DNS name. |
| `config.camera.switcher-input-invalid` | `switcherInput` is not positive. |
| `config.camera.switcher-input-duplicate` | Two cameras share an ATEM input. |
| `config.shot.id-duplicate` | Two shots share an `id`. |
| `config.shot.camera-unknown` | A shot references a camera that is not configured. |
| `config.shot.camera-not-ptz` | A shot references a `fixed` camera. |
| `config.shot.size-invalid` | A shot's `size` is not `full`, `waist` or `close`. |
| `config.previews.bandwidth-invalid` | `bandwidth` is outside 0–100. |
| `config.logging.level-invalid` | The level is not one of the four names. |
| `config.calibration.missing` | The resolved calibration file does not exist. |
| `config.calibration.invalid` | The calibration file is not JSON or not the shared shape. |
| `config.data-root-not-writable` | `%ProgramData%\ShoresVid` is not writable; the message names the path and the fix. |
| `config.cli.*` | Bad command line: missing value, repeated `--config`, or an unknown option. |
