# Camera button inventory

Read-only audit of the Companion configuration on the booth PC, taken 2026-12-09.
**No configuration change has been applied.** This document is the evidence base for
`camera-lock.md`.

## What was read

| Item | Value |
| --- | --- |
| Companion | 4.2.2+8755-stable-6b5530ac3d |
| Config DB | `%APPDATA%\companion\v4.2\db.sqlite` |
| DB SHA-256 | `86613CD1CB9194FA374ECF2191B4C5E5A472A1FD56FA77D1BD67D68F6F551116` |
| DB WAL / SHM | `db.sqlite-wal` 0 bytes; `db.sqlite-shm` 32,768 bytes |
| Full export | `GET http://192.168.10.101:8000/int/export/full` (gzip JSON) |
| Export SHA-256 | `35FB4E45C1382E8311E0DA1325B8ACB25CD80865AC2BFF353D1871BF68C35227` |
| Snapshot location | `%APPDATA%\companion\exports\shoresvid-2026-12-09\` (outside the repo) |

The database was copied read-only to a scratch directory before opening. Companion was
left running; no file it owns was written.

`db.sqlite` is a key/value store. Relevant tables:

- `pages` — one row per page. `id` is the page number as text; `value` is JSON with the
  page `name`, `id` and a `controls` map of `row -> column -> bank:<control id>`.
- `controls` — one row per button, keyed `bank:<control id>`. The JSON holds `style`,
  `feedbacks[]`, and `steps.<n>.action_sets.down[]` / `.up[]`.
- `connections` — one row per module instance, with `instance_type`, `label`,
  `config.host` and `enabled`.
- `surfaces` — one row; `streamdeck:A00NA53032G7RX`, an Elgato Stream Deck XL, 8 columns
  × 4 rows.

Cross-check: the same buttons and feedbacks appear in the `/int/export/full` export, so
the DB reading is not a stale or partial view.

## Connections that own cameras

| Connection ID | Module | Version | Label | Host | Enabled |
| --- | --- | --- | --- | --- | --- |
| `_luDHOJ8X4o4NcUkDQrZy` | `birddog-ptz` | 3.6.2 | Cam-1 | 192.168.10.183 | yes |
| `aw5uZlSPi2XVDxspEspFT` | `birddog-ptz` | 3.6.2 | Cam-2S | 192.168.10.137 | yes |
| `ep4x7NPp4pDHCPrDZuAoH` | `birddog-ptz` | 3.6.2 | Cam-3 | 192.168.10.149 | yes |
| `bNbttLUqlXgLbmyw4bb3n` | `birddog-ptz` | 3.6.2 | Cam-4 | 192.168.10.136 | yes |
| `0KskcrL6z2V-p_VlK6_jI` | `bmd-atem` | 3.20.1 | Atem | 192.168.10.159:9910 | yes |

All four camera connections are **enabled** in the live config. (ADR 0001's target state
is that Companion's `birddog-ptz` connections are disabled and ShoresVid owns the
cameras; that has not been applied yet. Until it is, Companion is the only camera owner
and this ticket is the guard.)

## Pages

| # | Name | Page ID | Camera-command buttons |
| --- | --- | --- | --- |
| 1 | Home | `G83UWDn15meIzrUBD_wEF` | 0 (see "Un-guarded camera-adjacent buttons") |
| 2 | Cam-1 Control | `atMVHFGuPiQNxy-xtVMgk` | 9 |
| 3 | Cam-2 Control | `mTd-cENeyTnXzU9Ip9SEj` | 9 |
| 4 | Cam-3 Control | `kH7H6DI9zdyUl4ovSdlgf` | 9 |
| 5 | Cam-4 Control | `2ZXqwbu4EAcs7bUN0JnFX` | 9 |
| 6 | Cam-1 Setup | `n-bfNFe0XVw0-3b80W716` | 26 |
| 7 | Cam-2 Setup | `QrtPwxTwY6928--98XnmF` | 15 |
| 8 | Cam-3 Setup | `t_1MoAro6KmUzNdIFQp7Z` | 26 |
| 9 | Cam-4 Setup | `o-HfWPFcRfw6nEkwCi1b7` | 26 |
| 10 | Lighting | `i8_SVkpt3Fq2GTOXR43wO` | 0 |
| 11 | Testing Grounds | `Y25GoSyddXVK8i4HPeaFm` | 1 |

Total: **130 buttons** that command a BirdDog camera.

Coordinates are `r<row>c<column>`, zero-based, matching Companion's button grid
(8 columns × 4 rows on the Stream Deck XL). "Down" is the press action; "up" is the
release action.

## Which ATEM input is which camera

The config does **not** store the ATEM input list. The Home page and every Control page
drive ATEM inputs 1–6 with program/preview buttons labelled `$(Atem:short_1)` …
`$(Atem:short_6)`, so six switcher inputs are in use, but the mapping from camera to
input is only in the switcher.

Expected mapping, to be confirmed on the ATEM (see `camera-lock.md`, step 0):

| Camera | Expected ATEM input |
| --- | --- |
| Cam-1 | 1 |
| Cam-2S | 2 |
| Cam-3 | 3 |
| Cam-4 | 4 |

The lock is only correct if this mapping is right. A wrong mapping silently guards the
wrong camera. This is gap G9 in `gaps.md`.

## Page 2 — Cam-1 Control (9 buttons)

All on connection **Cam-1** (`_luDHOJ8X4o4NcUkDQrZy`, 192.168.10.183), action
`recallPset`.

| Cell | Label | Preset |
| --- | --- | --- |
| r1c0 | `1` | 1 |
| r1c1 | `2` | 2 |
| r1c2 | `3` | 3 |
| r2c0 | `4` | 4 |
| r2c1 | `5` | 5 |
| r2c2 | `6` | 6 |
| r3c0 | `7` | 7 |
| r3c1 | `Full Stage` | 8 |
| r3c2 | `Sermon` | 9 |

## Page 3 — Cam-2 Control (9 buttons)

All on connection **Cam-2S** (`aw5uZlSPi2XVDxspEspFT`, 192.168.10.137), action
`recallPset`.

| Cell | Label | Preset |
| --- | --- | --- |
| r1c0 | `1` | 1 |
| r1c1 | `2` | 2 |
| r1c2 | `3` | 3 |
| r2c0 | `4` | 4 |
| r2c1 | `5` | 5 |
| r2c2 | `6` | 6 |
| r3c0 | `7` | 7 |
| r3c1 | `Full Stage` | **1** |
| r3c2 | `Crowd Wide` | **2** |

**Trap:** on Cam-2 the named buttons recall presets 1 and 2, not 8 and 9. The same page's
Save buttons (`r3c1 Save Full Stage`, `r3c2 Save Crowd Wide`) write presets 8 and 9. The
names promise one thing and the recall does another. Do not "fix" the numbers as part of
this ticket; record them as found, because the operator's existing memory is built on
them.

## Page 4 — Cam-3 Control (9 buttons)

All on connection **Cam-3** (`ep4x7NPp4pDHCPrDZuAoH`, 192.168.10.149), action
`recallPset`. Cells and presets are identical to page 2:

| Cell | Label | Preset |
| --- | --- | --- |
| r1c0 | `1` | 1 |
| r1c1 | `2` | 2 |
| r1c2 | `3` | 3 |
| r2c0 | `4` | 4 |
| r2c1 | `5` | 5 |
| r2c2 | `6` | 6 |
| r3c0 | `7` | 7 |
| r3c1 | `Full Stage` | 8 |
| r3c2 | `Sermon` | 9 |

## Page 5 — Cam-4 Control (9 buttons)

All on connection **Cam-4** (`bNbttLUqlXgLbmyw4bb3n`, 192.168.10.136), action
`recallPset`. Cells and presets are identical to page 2:

| Cell | Label | Preset |
| --- | --- | --- |
| r1c0 | `1` | 1 |
| r1c1 | `2` | 2 |
| r1c2 | `3` | 3 |
| r2c0 | `4` | 4 |
| r2c1 | `5` | 5 |
| r2c2 | `6` | 6 |
| r3c0 | `7` | 7 |
| r3c1 | `Full Stage` | 8 |
| r3c2 | `Sermon` | 9 |

## Page 6 — Cam-1 Setup (26 buttons)

Connection **Cam-1** (`_luDHOJ8X4o4NcUkDQrZy`, 192.168.10.183).

| Cells | Action | Parameter |
| --- | --- | --- |
| r0c5 | `pt` | `up_left` |
| r0c6 | `pt` | `up` |
| r0c7 | `pt` | `up_right` |
| r1c5 | `pt` | `left` |
| r1c6 | `pt` | `home` (no up/stop action) |
| r1c7 | `pt` | `right` |
| r2c5 | `pt` | `down_left` |
| r2c6 | `pt` | `down` |
| r2c7 | `pt` | `down_right` |
| r0c4 | `zoom` | `in` |
| r1c4 | `zoom` | `out` |
| r3c5 | `focus` | `near` |
| r3c6 | `focus` | `far` |
| r3c7 | `focusM` | `Toggle` |
| r1c0 | `savePset` | 1 |
| r1c1 | `savePset` | 2 |
| r1c2 | `savePset` | 3 |
| r2c0 | `savePset` | 4 |
| r2c1 | `savePset` | 5 |
| r2c2 | `savePset` | 6 |
| r3c0 | `savePset` | 7 |
| r3c1 | `savePset` | 8 |
| r3c2 | `savePset` | 9 |
| r0c3 | `zoomSpeed` | steps 1, 3, 5, 7 |
| r2c4 | `panSpeed` | steps 1, 5, 10, 15, 20 |
| r3c4 | `tiltSpeed` | steps 1, 5, 10, 15, 18 |

Every `pt`, `zoom` and `focus` button above has a matching `up` action sending
`stop` (except `home`). The eight direction buttons carry no visible label — the button
image is a PNG arrow; `HOME` is text.

## Page 7 — Cam-2 Setup (15 buttons)

Connection **Cam-2S** (`aw5uZlSPi2XVDxspEspFT`, 192.168.10.137). The Maki is a fixed box
camera, so this page has no pan/tilt controls.

| Cells | Action | Parameter |
| --- | --- | --- |
| r0c4 | `zoom` | `in` |
| r1c4 | `zoom` | `out` |
| r3c5 | `focus` | `near` |
| r3c6 | `focus` | `far` |
| r3c7 | `focusM` | `Toggle` |
| r1c0 | `savePset` | 1 |
| r1c1 | `savePset` | 2 |
| r1c2 | `savePset` | 3 |
| r2c0 | `savePset` | 4 |
| r2c1 | `savePset` | 5 |
| r2c2 | `savePset` | 6 |
| r3c0 | `savePset` | 7 |
| r3c1 | `savePset` | 8 (`Save Full Stage`) |
| r3c2 | `savePset` | 9 (`Save Crowd Wide`) |
| r0c3 | `zoomSpeed` | steps 1, 3, 5, 7 |

## Page 8 — Cam-3 Setup (26 buttons)

Connection **Cam-3** (`ep4x7NPp4pDHCPrDZuAoH`, 192.168.10.149). Cells and parameters are
identical to page 6.

## Page 9 — Cam-4 Setup (26 buttons)

Connection **Cam-4** (`bNbttLUqlXgLbmyw4bb3n`, 192.168.10.136). Cells and parameters are
identical to page 6; the only difference is the Save labels, which are single-line
(`Save Preset 1` … `Save Sermon`).

## Page 11 — Testing Grounds (1 button)

| Cell | Label | Connection | Action | Parameter |
| --- | --- | --- | --- | --- |
| r0c2 | (none; yellow) | Cam-4 (`bNbttLUqlXgLbmyw4bb3n`) | `recallPset` | `"1"` (string) |

This is a duplicate of a Cam-4 preset 1 recall on a scratch page. It is reachable from
the Lighting page (`Test`, r3c0) and by page-down, so it counts. r0c0 is Page Up, r1c0 is
the page number, r2c0 is Page Down, r2c2 is an empty button.

## Summary by camera

| Camera | Recall | Move (`pt`) | Zoom | Focus | Save | Speed | Total | Of which change the air picture |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Cam-1 | 9 | 9 | 2 | 3 | 9 | 3 | 35 | 23 |
| Cam-2S | 9 | 0 | 2 | 3 | 9 | 1 | 24 | 14 |
| Cam-3 | 9 | 9 | 2 | 3 | 9 | 3 | 35 | 23 |
| Cam-4 | 10 | 9 | 2 | 3 | 9 | 3 | 36 | 24 |
| **Total** | **37** | **27** | **8** | **12** | **36** | **10** | **130** | **84** |

"Change the air picture" = recall, `pt` (including `home`), zoom, and focus (including the
focus-mode toggle). Save writes a preset but does not move the camera; speed changes the
next move but does not move the camera now.

## Buttons that touch the cameras but are not camera moves

These are on page 1 (Home) and have **no guard**, by design of this ticket and recorded
as gaps:

| Cell | Label | What it does |
| --- | --- | --- |
| r3c0 | `Connect Refresh` | Disables Cam-4, Cam-1, Cam-3, Cam-2S, Atem and OBS; waits 1000 ms; re-enables OBS, Atem, Cam-2S, Cam-3, Cam-1, Cam-4. While it runs, camera control and tally are lost. |
| r3c1 | `Reboot Companio` | `internal.app_restart` — restarts Companion. No lock exists while it restarts. |

## Non-camera buttons on the camera pages

Every Control page (2–5) and the Home page carry ATEM buttons at r0c5–r0c7, r1c5–r1c7
(program inputs 1–6), r2c5–r2c7, r3c5–r3c7 (preview inputs 1–6), plus `AUTO` and `CUT`.
They select switcher sources; they do not command a camera. They are intentionally left
alone.

## Evidence

Representative rows, quoted from the `controls` table (whitespace added):

```json
{"id":"bank:tk3RECA73HZzUrfhdvwUA",
 "type":"button","style":{"text":"1",...},
 "steps":{"0":{"action_sets":{"down":[
   {"type":"action","connectionId":"_luDHOJ8X4o4NcUkDQrZy",
    "definitionId":"recallPset","options":{"val":1}}],"up":[]}}}}
```

`_luDHOJ8X4o4NcUkDQrZy` is Cam-1; this is page 2, r1c0 (from the `pages` row `"2"`,
`controls.1.0 = bank:tk3RECA73HZzUrfhdvwUA`).

```json
{"id":"bank:j39GOl0Go9721HhhURSfF",
 "type":"button","style":{"text":"In",...},
 "steps":{"0":{"action_sets":{
   "down":[{"connectionId":"_luDHOJ8X4o4NcUkDQrZy","definitionId":"zoom","options":{"val":"in"}}],
   "up":  [{"connectionId":"_luDHOJ8X4o4NcUkDQrZy","definitionId":"zoom","options":{"val":"stop"}}]}}}}
```

Page 6, r0c4 — zoom in, with an unguarded stop on release.

```json
{"id":"bank:U_D6UHgm2SQ5wTTlHBCXg",
 "type":"button","style":{"text":"",...},
 "steps":{"0":{"action_sets":{
   "down":[{"connectionId":"_luDHOJ8X4o4NcUkDQrZy","definitionId":"pt",
            "options":{"val":"up_left","posPan":"0000","posTilt":"0000",
                       "override":false,"panSpeed":9,"tiltSpeed":9}}],
   "up":  [{"connectionId":"_luDHOJ8X4o4NcUkDQrZy","definitionId":"pt","options":{"val":"stop"}}]}}}}
```

Page 6, r0c5 — pan/tilt up-left; the label is empty because the button uses a PNG arrow.

```json
{"id":"bank:t26JTDDm_UiTelugWazsu",
 "steps":{"0":{"action_sets":{"down":[
   {"connectionId":"bNbttLUqlXgLbmyw4bb3n","definitionId":"recallPset","options":{"val":"1"}}]}}}}
```

Page 11, r0c2 — Cam-4 preset 1 as a string, not a number.

The `pages` rows and the `controls` rows agree; the full export
(`/int/export/full`) shows the same action lists and adds the runtime feedbacks
(e.g. the Home program buttons use `bmd-atem` `program_bg`).

Every table above was generated by joining every non-empty
`pages[n].controls[row][column]` to its `bank:` row in `controls` and reading
`steps.*.action_sets.down/up[]`. No cell is inferred from a label or from memory; labels
are quoted only to help the operator find the button.
