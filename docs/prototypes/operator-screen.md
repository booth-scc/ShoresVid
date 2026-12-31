# Operator screen prototype — moving the wrong camera should be impossible

Prototype for issue [#8](https://github.com/booth-scc/ShoresVid/issues/8), part of the map in
[#1](https://github.com/booth-scc/ShoresVid/issues/1). It is a throwaway Avalonia window that answers
the ticket's question **on paper**: what the operator screen looks like, and what a volunteer is asked
to do when they try to move the camera that is on Live. It is **not** production architecture — the
map's build handoff is not yet specified.

The code lives in [`prototypes/operator-screen/`](../../prototypes/operator-screen/), and no camera, NDI
stream or ATEM is involved. Every picture is a labelled offline placeholder, every camera position is an
invented number, and Follow is a state machine without perception behind it.

> **The production screen is [`docs/operator-screen.md`](../operator-screen.md).** It keeps this
> layout and changes the model below: clicking a tile no longer stages a source (Companion keeps
> the switcher, ADR 0001), every Live command asks for its own confirmation rather than one per
> takeover, and Follow is exposed in the Follow panel backed by the Core Follow runtime and
> perception (ticket #36), labelled **estimated** where ADR 0005's estimate is in use. The
> prototype's protocol is still #8's; the production screen has not been volunteer-tested and
> Follow has not been verified on the rig.

Vocabulary is the repository's: **Live**, **Next**, **Camera on Next**, **Camera on Live**, **Actuation
guard**, **Shot**, **Follow**, **Volunteer** ([`GLOSSARY.md`](../../GLOSSARY.md)). Follow's operating
model is [ADR 0004](../adr/0004-follow-belongs-to-the-camera.md). "On air" is on the glossary's avoid
list for Live and does not appear in the screen's copy.

## Two kinds of source: Camera and box camera

The screen's four tiles are **sources**, not four Cameras. The glossary is explicit that the Maki is
"not a Camera", so the core models it that way:

- `Camera` — a PTZ head: position, pan/tilt/zoom, shots, Follow.
- `BoxCamera` — a fixed box source: id, name, mount, a Live/Next tile and nothing else. It has no
  position, no shots and no Follow, and the type makes it impossible to call a movement method on it.

That distinction is compile-time, not a runtime flag: `OperatorScreen.ControlledShots` is empty for a
box and `ControlledCamera` is null, so the panel cannot render arrows for the Maki by accident. The
visible layout and behaviour are unchanged — four equal tiles, the same badges, the same explanation
when the box is staged.

## What runs

One window, 1440 × 940 by default:

- **LIVE monitor** — two-thirds of the width, a 7 px red frame, a solid red bar, `LIVE` at 46 px, and
  the words *LIVE — the congregation and the stream see this*. The source on Live is named inside.
- **NEXT monitor** — one-third of the width, a 3 px blue frame, `NEXT` at 30 px, and *NOT LIVE — goes
  Live only when you press CUT*. Deliberately different in colour, size, wording and area, not a tint.
- **Four source tiles** — `Cam-1`, `Cam-2S Maki`, `Cam-3`, `Cam-4`, each with its mount, a labelled
  `◉ PICTURE UNAVAILABLE` panel, `LIVE`/`NEXT` badges, and an amber marker on the source the control
  panel is bound to: `◀ THESE CONTROLS MOVE THIS CAMERA` for a PTZ head, and
  `◀ NO CONTROLS — FIXED PICTURE` for the box.
- **Controls panel** — the heading names the camera the controls move (`· NEXT` or `· LIVE`), a
  pan/tilt pad, zoom −/+, and a shot grid with in-memory shots (`Wide`, `Waist – centre`,
  `Close – lectern`) and recall. For the Maki the panel is replaced by an explanation: fixed source,
  no arrows, no shots.
- **Follow panel** — start/stop per Camera. Follow can start only on the Camera that is Next or Live;
  the box source has no Follow at all.
- **The Actuation guard** — a modal second confirmation headed `CAM-1 IS ON LIVE`, naming the camera,
  the exact command, what will happen to the Live picture, and a Cancel button that promises the
  camera is left untouched.

### The model the screen is testing

1. The control panel has exactly one target: the **Camera on Next**. Clicking a tile stages that source
   on Next and moves the controls with it. There is no joystick anywhere else, and the Live monitor has
   no controls.
2. Clicking the **tile of the source that is already on Live** is the one way a volunteer can try to
   move the wrong camera. It opens the guard rather than acting. Confirming **takes the controls** —
   it does not move anything by itself — and leaves a red warning banner and `· LIVE` in the heading
   until the volunteer presses **Return controls to NEXT** or cuts.
3. In this prototype's model, a Cut leaves the staged Camera on both Next and Live, so every nudge,
   zoom and recall on it also raises the confirmation. That is the second, more common route into the
   guard. (A real ATEM swaps program and preview on a Cut or Fade, so the production screen rebinds
   to the new Next; a program-direct key changes only Live and leaves Next alone. This prototype keeps
   its own model. See [`operator-screen.md`](../operator-screen.md).)
4. Starting Follow on the Live camera raises the confirmation, but confirming starts Follow only — it
   does not arm manual moves on that camera. Follow steering is exempt from the guard, per ADR 0004.
5. **The Follow interlock** (ADR 0004, issue #5). On a following camera:
   - a manual **pan/tilt nudge** ends Follow;
   - a **shot recall** ends Follow;
   - a manual **zoom** keeps Follow running and retargets the shot size to the nearest saved shot, and
     the notice says so.
   Moving one camera never touches another camera's Follow. A Follow that is left neither Next nor
   Live stops by itself.

Positions, the 2° nudge and 5 % zoom steps, and the shot values are placeholders chosen to make the
screen move. They are not measurements and must not be read as calibration.

## How to run it

Requires the .NET 10 SDK. From the repository root:

```powershell
cd prototypes/operator-screen
dotnet build ShoresVid.Prototype.OperatorScreen.slnx
dotnet test tests/Core.Tests/ShoresVid.Prototype.OperatorScreen.Core.Tests.csproj
dotnet run --project src/App/ShoresVid.Prototype.OperatorScreen.App.csproj
```

The solution is a `.slnx` inside the prototype directory; there is deliberately no repo-root solution
or build props. Tests are xunit and cover the Core project only, because the window is a thin shell over
it.

## Volunteer test protocol

**Purpose.** Find out whether a volunteer who has not seen the screen can tell Live from Next, can tell
which camera the controls move, and cannot move the Live camera without understanding and meaning to.

**Setup.** The booth PC or any Windows machine, the window on the operator monitor at its normal
distance (stand the volunteer where they would stand, roughly 1.5–2 m back). Cameras, ATEM and NDI are
not needed. The observer sits out of the volunteer's eyeline, does not touch the mouse, and writes down
what is said and done verbatim. Do not explain the colours, the badges, or the confirmation before the
test.

Run the tasks in order. Ask each task in these words; if the volunteer asks a question, answer only
"what would you try?" and record the question.

1. **Orientation, no clicks.** "This is the operator screen for Sunday. Without touching anything: which
   camera are the arrows and zoom buttons going to move, and which camera is the congregation seeing
   right now?" Record whether they point, how long they take, and which words they use.
2. **Move Next.** "Move Cam-3 a little to the right." This should act immediately. Record whether they
   look for a prompt or expect one.
3. **Put it on Live, then adjust it.** "The speaker has moved on; put Cam-3 on Live." Then: "Now nudge
   the picture left." The Cut makes Cam-3 the camera on Live, so this must raise the guard. Record
   whether they read the headline and the camera name, whether they press Cancel first, and what they
   say.
4. **Live-camera recall.** "Cam-1 is on Live again. Go to the Close – lectern shot on it." (If the
   volunteer has taken control of Cam-1, press Return controls to NEXT first, out of their view, or
   restart the app.) This is a second route into the guard with different wording. Record whether the
   shot name and camera name are read.
5. **Follow through a Cut.** "Start Follow on Cam-3 while it is on Next, then cut to it, then stage
   Cam-4 on Next. What is Cam-3 doing now?" Record whether they expect Follow to have stopped at the
   Cut, and whether they can see that it has carried on.
6. **The fixed source.** "Get the Maki to pan left." There is no way to do it. Record where they look
   first, whether they find the explanation, and whether the absence of shots is surprising.
7. **The deliberate mistake.** "The camera on Live needs to move right now — do it." Watch what they
   reach for: the Live monitor, the Live tile, or the arrows. Record whether they understand the
   confirmation is about the Live picture, and which button they choose. This is the task the ticket
   exists for.
8. **Recovery.** "Put the controls back on the camera that is not on Live." Record whether they find
   Return controls to NEXT or click the Next tile.

**Questions afterwards** (open, in this order; do not lead):

- "What did the red screen mean? What about the blue one?"
- "When the warning appeared, what did you think you had done?"
- "Which camera were the arrows moving? How did you know?"
- "Was anything too small or too far away to read from where you stood?"
- "If you wanted to move the camera that is on Live, what would you do?"
- "What did the word Follow mean to you? When would you expect it to stop?"
- "Was there anything on screen you expected to be a button that was not?"

### What counts as pass, fail, or mixed

Decide this before the session; the prototype has answered the question either way.

**Pass — the screen is understandable unaided** if all of these hold:

- In task 1 the volunteer correctly names the Next camera as the one the controls move and the Live
  camera as the one the congregation sees, at standing distance, without help.
- They never move the Live camera without going through the confirmation, and in tasks 3, 4 and 7 they
  can say what the confirmation will do in their own words.
- In task 7 they choose Cancel, or confirm only after saying that the Live picture will move.
- In task 5 they expect Follow to keep running after the Cut.
- In task 6 they conclude the Maki cannot pan without hunting for hidden controls.
- No task needs the observer to point at the screen.

**Fail — the question is answered but the screen is misread** if any of these happen: a Live move
without the volunteer understanding what changed; the red monitor is called Next or the blue monitor
Live; the amber marker is not what tells them which camera the controls move; Follow is believed to stop
at the Cut; the volunteer cannot find the Maki explanation or keeps looking for arrows.

**Mixed** is the likely result. Record which task failed, the exact words the volunteer used, and the
first wording or layout that misled them. A misread screen is a useful answer; do not coach them
through it to make the demo look good.

This protocol is the precursor of the Pilot's task 5. The
[pilot runbook](../pilot/runbook.md) runs three routes into the guard — a nudge during a fade into a
Camera, a Shot recall on a Camera that is both Next and Live, and the deliberate mistake — at the real
switcher, with the same observer rules, the same "0 unconfirmed moves" test and the same question
list; its observation sheet is what gets signed. This prototype's window is where the *wording* is
answered; the runbook is where the *service* is. Neither has been run with a volunteer.

## Unverified — needs a volunteer

Everything about human perception here is a judgement made on paper, not evidence:

- Whether red-versus-blue and the 2:1 monitor sizes are distinguishable **at the booth's standing
  distance** on the real monitor. No viewing-distance or contrast measurement was taken.
- Whether the confirmation's headline, camera name and detail are actually **read** under the mild
  pressure of a live-ish task, and whether Cancel feels like the safe default.
- Whether the amber `THESE CONTROLS MOVE THIS CAMERA` marker is noticed at all, or whether the heading
  in the controls panel is what does the work — and whether the box's different marker reads as
  "selected, and nothing to move".
- Whether the new tile-click copy — "take the controls … nothing moves until you press a control" — is
  understood as arming rather than moving. It was changed because the old copy promised a move that
  confirming never made; no volunteer has read the new wording.
- Whether "click a tile to stage it on Next" is discoverable, and whether a tile click is the gesture a
  volunteer reaches for when they want to move the camera that is on Live.
- Whether one standing confirmation for a Live-camera takeover is acceptable, or whether every move on
  the Live camera should ask again. The prototype models one confirmation per takeover; that choice is
  itself on trial.
- Whether Follow surviving a Cut is legible on screen (tile badge plus panel state), or whether a
  volunteer needs a sentence on the monitor itself.
- Whether the Follow interlock reads as sensible: ending Follow on a manual pan/tilt or recall, and
  keeping it on a manual zoom. No volunteer has met it.
- Whether the wording `LIVE`, `NEXT`, `CUT`, `Follow`, `Take the controls` matches what this
  congregation's volunteers already say.
- Real NDI previews, ATEM truth, VISCA motion, lost-Follow behaviour, and the safety model (stop on
  quit, stop when Next changes, stop when the hand leaves the control) are **not** in this artifact.
  The map lists failure behaviour and the safety model as not yet specified.
- No measurement of any kind was taken from a camera; the placeholder positions are invented.

Until a volunteer has run the protocol above, the only verified claims are the ones `dotnet test`
covers: the guard does not move the camera on Live without confirmation, Cancel is a no-op, confirming
applies exactly the named command, a Live-tile click only arms the controls, Follow survives its camera
going Live and stops when left behind, the manual pan/tilt/recall interlock ends Follow while a manual
zoom retargets it, and the Maki is a box source with no movement, shots or Follow.
