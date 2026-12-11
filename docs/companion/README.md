# docs/companion

The record for locking Companion's camera-move buttons while their camera is on Live
(issue #6). Companion 4.2.2, Stream Deck XL, four BirdDog cameras, ATEM 1 M/E
Constellation HD.

## Status

| Thing | State |
| --- | --- |
| Config change in Companion | **Not applied** |
| Read-only pre-change snapshot + export | Taken 2026-12-09, hashed (`export.md`) |
| Button inventory | Done, 130 camera-command buttons on 9 pages (`camera-button-inventory.md`) |
| Change sheet | Written, executable (`camera-lock.md`) |
| Companion-side gaps | Recorded (`gaps.md`) |
| Live lock behaviour | **Unverified — the ATEM was offline** (192.168.10.159:9910 timed out on 2026-12-09) |

No button state, colour or refusal has been observed on air. Anything below marked
"verified" was verified against the configuration, the installed modules and Companion's
own code/docs — not against a live tally.

## Files

- `camera-button-inventory.md` — every page, every button that moves, zooms, focuses or
  recalls a preset on a camera, with connection, IP, action and preset evidence.
- `camera-lock.md` — the change sheet: the exact feedback that locks and dims each
  button, the action gate that refuses the press, the styling, page by page.
- `gaps.md` — what Companion cannot guard, and what the app's Actuation guard must cover.
- `export.md` — snapshot paths, SHA-256, export/restore procedure.

## In one paragraph

Companion 4.2.2 cannot disable a button. The workable mechanism is an action-level
`Logic: If statement` gate around the camera action, conditioned on the ATEM
`Tally: Program` feedback for that camera's input (inverted) and on the ATEM connection
being OK, plus a `Tally: Program` feedback that turns the key face into a large red
`ON AIR / LOCKED` banner. The gate stops the command reaching the camera; the key still
clicks. A move already in progress when the camera goes Live is not stopped. That, and
everything else outside the buttons, is in `gaps.md`.

## What is applied vs planned

- **Applied:** the snapshot/export and this documentation only. Nothing in Companion has
  been edited.
- **Planned, Tier 1:** 84 buttons (all recall, pan/tilt/home, zoom and focus) get the
  visual lock and the action gate.
- **Planned, Tier 2 (optional):** 36 Save Preset buttons get the gate.
- **Not planned:** 10 speed buttons (zoom/pan/tilt speed) — they do not move the camera.

## Live-test steps that need the ATEM powered

Do these before a service, with the pre-change export in hand.

1. **Power the ATEM** at 192.168.10.159; wait for the `Atem` connection in Companion to
   show OK.
2. **Confirm the camera-to-input mapping** in the `Tally: Program` input dropdown
   (Cam-1 → 1, Cam-2S → 2, Cam-3 → 3, Cam-4 → 4 expected). Wrong mapping = wrong camera
   guarded.
3. **ATEM off / unreachable:** the Tier 1 buttons must show `NO TALLY / LOCKED` and a
   press must not move the camera. With the ATEM merely powered down, this is easy to
   test first.
4. **Cam-1 on program:** page 2 must be nine red `ON AIR / LOCKED` keys. Press each; the
   picture must not move. The key will still click.
5. **Cam-1 off program:** the buttons return to normal; press a recall and confirm the
   shot moves.
6. **Repeat 4–5 for Cam-2S, Cam-3, Cam-4**, and check page 11 r0c2 (Cam-4 preset 1).
7. **The in-flight move:** hold a slow pan on Cam-3 and cut Cam-3 to program. Record how
   long it keeps moving after the cut. This is expected to fail (gap G1) and is the
   honest result to report.
8. **Restart Companion** and confirm the buttons come up `NO TALLY / LOCKED` until the
   ATEM connects, never live without the guard.
9. **Re-export and hash** the post-change config (`export.md`).

## Two context notes

- **ADR 0001 is not yet in force.** It says Companion's `birddog-ptz` connections are
  disabled and ShoresVid owns the cameras. The live config still has all four enabled, so
  Companion is currently the only camera owner. This lock is the stopgap until ShoresVid
  takes the cameras; then the lock must live in the app's Actuation guard, not here.
- **The Cam-2 named-preset trap.** On the Cam-2 Control page, `Full Stage` and
  `Crowd Wide` recall presets 1 and 2, while the Cam-2 Setup page saves `Full Stage` and
  `Crowd Wide` to presets 8 and 9. The names lie. Do not silently renumber them during
  this change; the operator's memory is built on the current behaviour.

## No change applied

To be explicit: **no Companion configuration has been modified, no export has been
imported, no camera has been moved, and the Live-lock has not been observed.** The
snapshot was read-only. The lock is unverified until the ATEM is reachable and the steps
above are run.
