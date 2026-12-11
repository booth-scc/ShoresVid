# Camera lock — change sheet

Companion 4.2.2 on the booth PC. Locks every button that can move, zoom, focus or recall
a preset on a camera while that camera is on Live.

**No change has been applied.** This sheet is unexecuted. The Live behaviour is unverified
because the ATEM is offline (192.168.10.159:9910 timed out on 2026-12-09).

Read `camera-button-inventory.md` first; it has the cells, connections and preset numbers.

## The mechanism, and its limits

Companion 4.2.2 has no per-button "locked" state and no feedback-driven Disable. An
individual action or feedback can be switched off by hand in the editor (a static
`disabled` flag), but no feedback can drive that flag, and a feedback cannot stop a press
or grey a key out so it does not accept input. What 4.2.2 does have is an **action-level
gate**:

- `internal` action **"Logic: If statement"** (`logic_if`) runs its child boolean
  feedbacks; if all are true it runs the actions in **Then**, otherwise the actions in
  **Else**.
- `bmd-atem` feedback **"Tally: Program"** (`program_tally`), option `input`, is true when
  that ATEM input has program tally. Verified in
  `%APPDATA%\companion\modules\bmd-atem-3.20.1\main.js` (the `ProgramTally` definition,
  enum value `program_tally`, default style white on red).
- `internal` feedback **"Connection: When matches specified status"**
  (`instance_custom_state`), options `instance_id` and `state`, is true when the
  connection's status category matches. Verified in
  `C:\Program Files\Companion\resources\main.js`.
- Boolean feedbacks show an **Invert** checkbox unless the module already defines an
  invert option (`shouldShowInvertForFeedback` in the core). `program_tally` has no such
  option, so it can be inverted.
- Feedback style can override **Text, Font Size, PNG, Text Alignment, Color,
  Background** — the UI's "Change style properties" list. Verified in the admin bundle.
  Feedbacks are applied on top of the button style in order.

So the press is refused in the only way Companion can refuse it: **the key still presses,
but the camera action is never executed**, because the `logic_if` condition is false and
the Else branch is empty. No move, zoom, focus or recall command from that press reaches
the BirdDog. On a hold-to-move button the release `stop` still goes out; that is a stop,
not a move, and is harmless when the move never started.

What this cannot do:

- It cannot stop a move that has already been commanded. A held pan/tilt/zoom keeps
  moving until the operator releases it (the release `stop` still fires) or the camera
  stops itself.
- It cannot suppress the press animation or stop the key from registering.
- It is not instantaneous: the tally feedback updates when the ATEM pushes a tally
  change, so a press in the few milliseconds between the cut and the feedback update can
  still get through.
- It cannot cover a trigger or another button that calls the `birddog-ptz` action
  directly, or any other software that talks to the camera.
- It depends on the ATEM connection being healthy. Left alone, a dead ATEM loses tally and
  the guard fails **open**. The second condition below makes it fail **closed** instead.

## Style: obvious from the operator's position

Do not use a small tint. While the camera is Live, the entire key face becomes a red
banner with two lines of large white text. The normal label is replaced.

| Property | Live state | ATEM-not-OK state |
| --- | --- | --- |
| Text | `ON AIR\nLOCKED` (type backslash-n; same convention as the existing `Save\nPreset\n1` labels) | `NO TALLY\nLOCKED` |
| Font Size | `24` | `24` |
| Color | `16777215` (#FFFFFF) | `16777215` (#FFFFFF) |
| Background | `16711680` (#FF0000) | `4473924` (#444444) |
| Text Alignment | `center:center` | `center:center` |

The existing camera labels are `auto` or `18`; 24 is visibly larger, and two lines fill
the key. Red matches the ATEM program colour already used on the Home page, so the deck
speaks one language: red = on air.

For a Stream Deck XL at 96 px per key this is legible across the booth. If the operator
still finds 24 too small, 28 is the next step; do not go below 20.

## Preconditions

1. Take the pre-change export (see `export.md`). Do not start without it.
2. Power the ATEM and wait for the `Atem` connection to show **OK** in Companion.
3. Confirm the camera-to-input mapping. On an empty button (page 11 r2c2 is free), add a
   throwaway **Tally: Program** feedback and open the **Input** dropdown. The switcher's
   input names are listed there; delete the feedback afterwards. Match:
   - Cam-1 → the input named for Cam-1 (expected 1)
   - Cam-2S → the input named for Cam-2S (expected 2)
   - Cam-3 → the input named for Cam-3 (expected 3)
   - Cam-4 → the input named for Cam-4 (expected 4)

   If the names are not readable in the dropdown, press each Home program button and
   watch the multiview. Record the mapping at the top of this file before continuing.
   A wrong mapping guards the wrong camera and looks like it works.

## Tier 1 — the 84 buttons that can change the air picture

For **each** button below, make two changes.

### Change A — the visual lock (feedback)

1. Click the button in the page grid.
2. Right panel → **Feedbacks** → **+ Add feedback**.
3. Choose connection **Atem** → **Tally: Program**.
4. Set **Input** to this camera's input.
5. In **Change style properties**, tick **Text**, **Font Size**, **Color**,
   **Background**.
6. Set the values from the style table above (`ON AIR\nLOCKED`, 24, white, red).
7. Add a second feedback: **Companion** (internal) → **Connection: When matches
   specified status**.
8. Set **Connection** = `Atem`, **State** = `OK`, and tick **Invert**.
9. In **Change style properties**, tick **Text**, **Font Size**, **Color**,
   **Background**; set `NO TALLY\nLOCKED`, 24, white, #444444.
10. Order: the `Tally: Program` feedback first, the `Connection` feedback second, so the
    no-tally state wins if both ever evaluate true.

### Change B — the refusal (action gate)

1. Still in the button, open **Actions**.
2. Find the camera action in the **down** action set (the press action).
3. Add a new action: **Companion** (internal) → **Logic: If statement**.
4. Under **When True**, **+ Add condition** → **Atem** → **Tally: Program** → same
   **Input** → tick **Invert**.
5. Add a second condition: **Companion** → **Connection: When matches specified
   status** → **Connection** = `Atem`, **State** = `OK` (not inverted).
6. Under **Then**, **+ Add action** → the camera connection (e.g. `Cam-1`) → the same
   action with the same options as the original.
7. Delete the original camera action from the **down** set. The `logic_if` is now the
   only down action.
8. Leave **Else** empty.
9. Do not touch the **up** action set. The `stop` on release must always fire.

Result: the camera action runs only when the Atem is OK **and** this camera is not on
program. When the camera is on program the Else branch is empty, so no camera command
from the down action is sent to the BirdDog.

### Page 2 — Cam-1 Control (connection Cam-1, 192.168.10.183)

| Cell | Label | Action to put in Then | Preset |
| --- | --- | --- | --- |
| r1c0 | 1 | `recallPset` | 1 |
| r1c1 | 2 | `recallPset` | 2 |
| r1c2 | 3 | `recallPset` | 3 |
| r2c0 | 4 | `recallPset` | 4 |
| r2c1 | 5 | `recallPset` | 5 |
| r2c2 | 6 | `recallPset` | 6 |
| r3c0 | 7 | `recallPset` | 7 |
| r3c1 | Full Stage | `recallPset` | 8 |
| r3c2 | Sermon | `recallPset` | 9 |

- [ ] 9 buttons done

### Page 3 — Cam-2 Control (connection Cam-2S, 192.168.10.137)

| Cell | Label | Action to put in Then | Preset |
| --- | --- | --- | --- |
| r1c0 | 1 | `recallPset` | 1 |
| r1c1 | 2 | `recallPset` | 2 |
| r1c2 | 3 | `recallPset` | 3 |
| r2c0 | 4 | `recallPset` | 4 |
| r2c1 | 5 | `recallPset` | 5 |
| r2c2 | 6 | `recallPset` | 6 |
| r3c0 | 7 | `recallPset` | 7 |
| r3c1 | Full Stage | `recallPset` | **1** |
| r3c2 | Crowd Wide | `recallPset` | **2** |

Keep the numbers as they are. The names on this page do not match the Save buttons.

- [ ] 9 buttons done

### Page 4 — Cam-3 Control (connection Cam-3, 192.168.10.149)

Same cells and presets as page 2 (r3c1 = 8, r3c2 = 9).

- [ ] 9 buttons done

### Page 5 — Cam-4 Control (connection Cam-4, 192.168.10.136)

Same cells and presets as page 2 (r3c1 = 8, r3c2 = 9).

- [ ] 9 buttons done

### Page 6 — Cam-1 Setup (connection Cam-1, 192.168.10.183)

| Cells | Action to put in Then | Parameter |
| --- | --- | --- |
| r0c5, r0c6, r0c7, r1c5, r1c7, r2c5, r2c6, r2c7 | `pt` | the existing direction (`up_left`, `up`, `up_right`, `left`, `right`, `down_left`, `down`, `down_right`) |
| r1c6 | `pt` | `home` |
| r0c4, r1c4 | `zoom` | `in`, `out` |
| r3c5, r3c6 | `focus` | `near`, `far` |
| r3c7 | `focusM` | `Toggle` |

Eight direction buttons have a PNG arrow and no text label; `HOME` is text. Each direction,
zoom and focus button also has an `up` `stop`; leave it outside the gate.

- [ ] 9 `pt` done
- [ ] 2 `zoom` done
- [ ] 3 `focus` done

### Page 7 — Cam-2 Setup (connection Cam-2S, 192.168.10.137)

| Cells | Action to put in Then | Parameter |
| --- | --- | --- |
| r0c4, r1c4 | `zoom` | `in`, `out` |
| r3c5, r3c6 | `focus` | `near`, `far` |
| r3c7 | `focusM` | `Toggle` |

No pan/tilt: the Maki is a fixed box camera.

- [ ] 2 `zoom` done
- [ ] 3 `focus` done

### Page 8 — Cam-3 Setup (connection Cam-3, 192.168.10.149)

Same cells as page 6.

- [ ] 9 `pt` done
- [ ] 2 `zoom` done
- [ ] 3 `focus` done

### Page 9 — Cam-4 Setup (connection Cam-4, 192.168.10.136)

Same cells as page 6.

- [ ] 9 `pt` done
- [ ] 2 `zoom` done
- [ ] 3 `focus` done

### Page 11 — Testing Grounds (connection Cam-4, 192.168.10.136)

| Cell | Action to put in Then | Parameter |
| --- | --- | --- |
| r0c2 | `recallPset` | `1` (string in the stored config; the UI shows 1) |

- [ ] 1 button done

Tier 1 total: **84 buttons** across pages 2–9 and 11.

## Tier 2 — Save Preset (36 buttons, recommended)

Saving a preset does not move the picture, but it can overwrite a shot while the camera
is Live. The same gate works; the visual is optional.

| Page | Cells | Presets |
| --- | --- | --- |
| 6 (Cam-1) | r1c0, r1c1, r1c2, r2c0, r2c1, r2c2, r3c0, r3c1, r3c2 | 1–9 |
| 7 (Cam-2S) | r1c0, r1c1, r1c2, r2c0, r2c1, r2c2, r3c0, r3c1, r3c2 | 1–9 (`Save Full Stage` = 8, `Save Crowd Wide` = 9) |
| 8 (Cam-3) | same as page 6 | 1–9 |
| 9 (Cam-4) | same as page 6 | 1–9 |

- [ ] 36 buttons done

## Tier 3 — speed buttons (10, no gate)

`zoomSpeed`, `panSpeed` and `tiltSpeed` change the next move's speed; they do not move
the camera. Leave them unguarded. Do not add the visual lock: a red face on a speed
button would compete with the "this camera is on air" signal.

| Page | Cells |
| --- | --- |
| 6 (Cam-1) | r0c3, r2c4, r3c4 |
| 7 (Cam-2S) | r0c3 |
| 8 (Cam-3) | r0c3, r2c4, r3c4 |
| 9 (Cam-4) | r0c3, r2c4, r3c4 |

## Fail-closed trade-off

The second condition (`Atem` status = OK) means that **while the switcher is off or
Companion cannot reach it, every guarded camera button refuses and shows
`NO TALLY / LOCKED`.** That is the safe choice for a service: the operator cannot move a
camera when the system does not know what is on air. It is inconvenient at a rehearsal
with the switcher powered down; power the switcher, or accept that camera buttons are
locked.

If the booth lead prefers fail-open, omit the second condition. Then a dead ATEM allows
all moves. Do not do that on a Sunday without recording the decision.

## Verification after the change

1. Re-export the config and hash it (`export.md`).
2. With the ATEM off: pages 2–9 should show `NO TALLY / LOCKED` on the Tier 1 buttons;
   pressing one must not move the camera.
3. With the ATEM on, put Cam-1 on program. Page 2 should be nine red `ON AIR / LOCKED`
   keys. Press each; the camera must not move. The key still clicks; that is expected.
4. Take Cam-1 off program. The buttons return to normal; press a recall and confirm the
   shot moves.
5. Repeat for Cam-2S, Cam-3 and Cam-4.
6. Start a slow pan on Cam-3, then cut Cam-3 to program while holding. The pan continues
   until release. Record the time it stayed on air moving — this is the known gap G1.

## What "done" looks like

- 84 (or 120 with Tier 2) buttons carry the `logic_if` gate.
- 84 buttons carry the `Tally: Program` visual lock and the no-tally visual.
- No `up` stop action was moved inside a gate.
- The export from after the change is stored and hashed.
