# The operator screen

Ticket: [#16](https://github.com/booth-scc/ShoresVid/issues/16), part of the map in
[#1](https://github.com/booth-scc/ShoresVid/issues/1). Code:
[`src/ShoresVid.App/Operator/`](../src/ShoresVid.App/Operator/) and
[`MainWindow.axaml`](../src/ShoresVid.App/MainWindow.axaml). Failure wording is in
[failure-states](operator-screen-failure-states.md).

This is the production screen over the Core modules: switcher truth (#11), the camera transport
(#12), the Actuation guard (#13), the safety work (#14), NDI previews (#15) and the Follow runtime
and perception (#35, #36). Its layout follows [the prototype](prototypes/operator-screen.md); its
behaviour is the guard's and the Follow runtime's, and the model is tested in
[`tests/ShoresVid.App.Tests/Operator`](../tests/ShoresVid.App.Tests/Operator/).

It has **not** been run with a volunteer, at booth distance, or against an ATEM, a camera or an NDI
source. Ticket [#8](https://github.com/booth-scc/ShoresVid/issues/8) still owns that protocol, and
its findings may change the layout and the confirmation model.

## What is on screen

- **LIVE** — two-thirds of the width, a 7 px red frame, a solid red bar, `LIVE` at 44 px, and
  *LIVE — the congregation and the stream see this*. The source on Live is named underneath.
- **NEXT** — one-third of the width, a 3 px blue frame, `NEXT` at 30 px, and *NOT LIVE — the
  congregation sees this only after a cut on the Stream Deck*. Deliberately different in colour,
  size, wording and area, not a tint.
- **Four source tiles** — `Cam-1`, `Cam-2S Maki`, `Cam-3`, `Cam-4`, in config order, each with its
  model, a mount label, its switcher input, a Preview (or a labelled placeholder), `LIVE`/`NEXT`
  badges, the camera link state and a Follow line. A following Camera carries a `FOLLOWING` badge
  (or `LOST` while its person is not in the Picture) and a plain state line: `Following`, `Lost —
  holding the shot`, **estimated geometry**, or the plain stopped/unavailable reason. A fixed
  source says `fixed source — never follows`. The tile the controls are bound to carries
  `THESE CONTROLS MOVE THIS CAMERA`; a fixed source carries
  `NO CONTROLS — FIXED PICTURE` instead, so the Maki is never shown as movable or as a Camera.
- **Controls panel** — the heading names the Camera the controls move (`· NEXT`, `· LIVE`, or
  `· LIVE — both sides of a transition`), with pan/tilt, zoom and the Shot grid from config.
- **Follow panel** — one row per source: Start on the Camera on Next, Stop for every following
  Camera, the state (Following, Lost, estimated geometry, stopped or unavailable reason), Shot size
  and the manual Handoff wording. No sliders or tuning controls.
- **One banner** at the top for the current primary failure, with the cause and what the volunteer
  can do. Everything else stays on its tile.

When the switcher has not reported Live and Next, both monitors say
`state unknown — switcher not connected` and no tile carries a `LIVE` or `NEXT` badge. That is the
whole point: a guessed tally is worse than an honest unknown.

## One target, raw counts

The controls act on the **Camera on Next**. There is no joystick anywhere else and the Live monitor
has no controls. A camera that is on Live but not on Next cannot be moved from this screen: put it on
Next on the Stream Deck first. The guard's confirmation is reachable when the command target is both
Next and Live: during a transition (the incoming Camera is Next and Live), or when the ATEM's preview
is set to the program input (`Next == Live`). A Cut or Fade swaps program and preview, so the panel
rebinds to the new Next, and the camera just cut to cannot be nudged until it is back on Next. A
program-direct key changes only Live and leaves Next where it was, so the panel stays on whatever
Camera is on Next; the app never assumes the outgoing Live became Next. That is the
deliberate consequence of #13 and #16, and it is #8's question. The panel sends every command through
`CameraCommandService` (through the App's `ICameraCommands` adapter); the view has no transport
reference. A Live command is not special-cased in the screen: the guard returns
`NeedsConfirmation` and the dialog is rendered from the guard's own `ConfirmationRequest` text.

Nudges and zooms are **raw transport counts** — pan ±120, tilt ±80, zoom ±80 — not degrees and not
directions. The research leaves pan sign, tilt inversion and zoom direction unverified, so every
visible label and log says `pan −120 counts`, `pan +120 counts`, `tilt +80 counts`,
`tilt −80 counts`, `zoom +80 counts` or `zoom −80 counts`, never *left*, *right*, *up*, *down*,
*in* or *out*. The handlers and identifiers use the same signs (`PanNegative`, `PanPositive`,
`TiltPositive`, `TiltNegative`, `ZoomPositive`, `ZoomNegative`). The confirmation follows the
guard's wording. The step sizes are provisional; none of them is calibrated. Arrow glyphs, if the
layout ever draws them, are decoration: the docs say the spatial direction is unverified, so the
words must not claim one.

Shots come from `shots[]` in config, filtered to the Camera on Next. A Shot with a null count is
shown as `Name — not saved yet` and cannot be pressed. The Maki has no shots because the type is
`fixed` and the screen filters by camera id.

**Saving a Shot.** The Shot grid has a name field, an optional Shot size selector (`size: unset` by
default, or `full`, `waist` or `close`) and a `Save shot` button for the Camera on Next.
It writes the reported pan/tilt/zoom and, when selected, `size` into the config's `shots[]` through
[`ShotStore`](../src/ShoresVid.Core/Configuration/ShotStore.cs): a temp file in the same folder,
then a replace, so a failed write leaves the old config untouched and preserves every other field
(including unknown keys). It refuses a blank or duplicate name, a fixed source, and a camera with
no current reported position. It sends **no camera command** — the Actuation guard is not involved.
The grid and the guard's shot list update in place, so the new Shot can be recalled without a
restart; the running Follow runtime reads the guard's reloaded list on its next tick. A saved
`size` lets a later manual zoom during Follow retarget the framing rule to that declared Shot size;
a Shot with no declared size leaves the current Follow Shot size unchanged and says so. The
end-to-end test saves a Close shot through the real guard and Follow runtime, zooms manually, and
asserts the running Follow adopts Close. A Shot is saved from the camera's *current* position, so
it is only meaningful after the camera has answered its position inquiry.

## What this ticket changed from the prototype

**No staging and no cutting.** Companion keeps the switcher (ADR 0001: one owner per camera; the
Stream Deck hosts the switcher buttons). A tile click in this app does nothing — there is no
handler, no `Stage`, no `Cut` and no command that sets Next. The prototype's *click a tile to stage
it on Next* model is gone because two apps writing the switcher would repeat the two-controller
problem ADR 0001 rejects. The volunteer stages and cuts on the Stream Deck; this screen reads Next
and moves the camera that is on it. That also removes the prototype's "take the controls" state and
its amber marker that said the controls had been taken; the controls simply follow Next.

**A confirmation on every Live command.** The prototype asked once per Live move. This build
asks on every pan, tilt, zoom, Shot recall and Follow start on a target that is Live, which is the
stricter reading in [`actuation-guard.md`](actuation-guard.md). The dialog names the camera, the
exact command, the effect on the Live picture, and offers Cancel; Cancel is the guard's no-op, so the
screen can promise *nothing moved*. During a transition the incoming Camera is both Next and Live, so
a command on it asks for confirmation; the screen never targets the outgoing camera. While a
confirmation is open, pressing any control (including a hold or `Save shot`) does not act and says
*Finish or cancel the Live confirmation first.*; it never silently does nothing.

**Follow is on the screen.** The Follow panel drives the Core Follow runtime
([`IFollowRuntime`](../src/ShoresVid.Core/Follow/FollowRuntimeTypes.cs)) through the session's
`FollowRuntime`; the screen never sees a transport or a VISCA byte. The panel and the session are
wired by ticket #36:

- **Start** appears for the Camera on Next, and never for a fixed source (the Maki says
  `fixed source — never follows` and has no Follow control). On Next alone it starts with no
  confirmation. When that Camera is also Live (`Next == Live`, or during a transition) the runtime
  returns the Actuation guard's `NeedsConfirmation`; the existing dialog renders the guard's
  headline, detail and button labels **verbatim**. Cancel leaves the Camera untouched and starts
  nothing; Confirm starts Follow through the runtime and **does not arm manual controls or a
  hold**. A refusal starts nothing and shows the runtime's plain reason (offline or connecting
  Camera, no reported position, calibration that cannot drive it with its missing fields named, no
  fresh Picture, perception not ready or a missing/corrupt model, unknown switcher, or a refused
  guard policy) on the notice line, the Follow panel row and the tile. Follow failures never raise
  a blocking banner: manual controls, Previews and Shots keep working.
- **Stop** appears for every following Camera — including one on Live that is no longer on Next
  after a Cut or Fade — and needs **no confirmation**. The safety supervisor's stop notice names
  the cause and delivery outcome (`Cam-3 stopped: the volunteer stopped Follow. The camera
  acknowledged the stop.` or the undelivered transport reason). Stop is not blocked by an open
  confirmation for another command.
- **Per-Camera state** is on the panel row and the tile: `Follow` shows `Following`, `Lost — holding
  the shot and waiting`, the Shot size, **estimated geometry** whenever ADR 0005's declared curve,
  speed cap, assumed zoom direction or conservative horizon is in use, and a plain unavailable or
  stopped reason. Leaving Next/Live clears the state and shows why (`LeftNextOrLive`); a perception
  fault, offline Camera or unknown switcher also stops Follow and shows its cause.
- **Handoff is two deliberate actions**: start Follow on the new Next, then stop the old Camera.
  Nothing starts or stops automatically; two Cameras (Live and Next) can show Following at once
  during Handoff. There are no tuning sliders or framing controls on the screen; the framing rule
  in use is logged by the runtime at start.
- **Session wiring and shutdown.** `OperatorSession` constructs `FollowRuntime` with the switcher,
  `CameraCommandService`, `CameraSafetySupervisor`, the Preview engine's frame taps (the single
  receiver per Camera, never a second receiver) and the pre-warmed perception engine. The ONNX
  sessions are pre-warmed off the UI thread at startup; missing or corrupt models leave the rest of
  the screen working with a named availability reason. On close the session stops and disposes the
  Follow loops before the safety supervisor's `Quit` stop, then runs the existing switcher, command
  service, perception and preview teardown inside the 2 s shutdown budget; the NDI hard-exit
  behaviour is unchanged.
- **Shot size.** `Save shot` offers optional `size` (`full`, `waist`, `close`) defaulting to unset,
  writes it with the Shot to `config.json`, and reloads the guard's Shot list, which the running
  Follow runtime reads. A later manual zoom keeps Follow running and retargets the nearest saved
  Shot's declared size; when the nearest Shot has no declared size, Follow keeps its current size
  and says **unchanged**.

No ATEM, Camera, NDI source, GPU or volunteer has been used to verify the Follow panel yet; the
Pilot judges it. The screen's claims are the offline tests listed below.

**Next's copy names the Stream Deck.** The prototype said *goes Live only when you press CUT*. This
screen has no CUT, so the sentence would point at a button that is not there. It now says the
congregation sees the source only after a cut on the Stream Deck.

## Safety stops

`CameraSafetySupervisor` runs in the session. A stop it decides on is reported in the controls
panel's notice line with the supervisor's cause, never a cause inferred from the last button:

> Cam-3 stopped: the camera's control link went offline. The camera acknowledged the stop.
>
> Cam-3 stopped: the camera went Live. The stop was not confirmed: no reply to stop.

A stop whose delivery is `Skipped` (nothing was in flight) is not shown, because nothing changed; it
is still in the safety log.

The pad and zoom buttons are **press-and-hold**, and that is the product path for the held-move
lease. Pointer-down calls `BeginHold`, sends one absolute nudge immediately, repeats it every
**200 ms** while held, and renews the lease every **100 ms** (10 Hz). The window's 50 ms timer pumps
both. Pointer-up, a lost pointer capture, a disabled panel, or any supervisor stop (`NextChanged`,
`WentLive`, `LeaseLost`, `Released`, `Offline`, `Quit`, `VolunteerStop`, `LeftNextOrLive`,
`SwitcherUnknown`, `PerceptionFault`) ends the hold; the supervisor's stop is shown
with its own cause. Follow stops go through the same notice line: `VolunteerStop` (volunteer Stop,
manual pan/tilt or Shot recall), `LeftNextOrLive`, `SwitcherUnknown`, `Offline`, `PerceptionFault`
and `Quit` all produce `... stopped: <cause>. <delivery>` with the camera's acknowledgement or the
reason it was not confirmed. A Live press that raises the confirmation abandons the hold immediately — nothing
moved, so no stop is sent — and shows one dialog, never one per repeat. If a supervisor stop
arrives while a nudge is in flight, that generation of the hold is finished: the screen starts no
further nudge and never sends a `Released` stop over the supervisor's cause. It logs
`actuation.hold.stopped` with the cause it received (for example `NextChanged`).

The 200 ms repeat interval is **uncalibrated**: no held nudge has been sent to a camera, and 200 ms
is a placeholder for the first rehearsal, not a measured safe rate. A held move is a **sequence of
absolute nudges**, not a velocity command: each repeat re-reads the reported position and asks the
guard again, so a refusal, a changed Next or a camera going offline ends the sequence rather than
streaming motion.

## Rendering previews

`PreviewSurface` draws one `PreviewFrame` by copying rows at the frame's own stride into a
BGRA8888 bitmap; `PreviewBitmap.TryCopy` is the tested seam. Copying `width × height × 4` from a
padded sender would shear the picture, so the row copy is deliberate.

When there is no frame, the surface draws nothing and the tile overlays a labelled placeholder. The
placeholder names the expected NDI source (`No picture — waiting for NDI source “CAM3 (NDI)”`); it
is never a black rectangle that could be mistaken for a dark stage. A stale frame is dropped after
two seconds rather than left on screen as if it were current. The receiver asks NDI for BGRA/BGRX;
a frame in another format is refused with the format's name instead of being drawn incorrectly.

## Mount labels

The config schema has no `mount` field and this ticket does not change the schema. The tile's mount
line is the deployment record from [`calibration/cameras.json`](../calibration/cameras.json)'s
per-camera notes, held as a small table in `SourceTileViewModel`; an unknown camera id falls back to
the model name. Moving mounts into config is a schema change for another ticket.

## Running it

```powershell
dotnet build ShoresVid.slnx
dotnet test ShoresVid.slnx
dotnet run --project src\ShoresVid.App -- --config "$env:ProgramData\ShoresVid\config.json"
```

A valid config starts the ATEM reader, the guarded camera service and the NDI preview engine. A
config error starts none of them: the screen opens on the config banner and refuses every command.
`ui.kiosk` or `--kiosk` still opens full screen with no chrome, and `Ctrl+Shift+Q` still leaves it.
`--monitor <n>` (1-based) opens the window on that attached monitor, so a multi-screen booth can put
the operator screen where the volunteer stands; a number that names no monitor is a logged error and
exit code **2**, never a quiet wrong-screen start (see
[`docs/distribution/install.md`](distribution/install.md#kiosk-and-the-operator-monitor)). A syntax
error in `--monitor` also exits 2 before the app starts. A normal close logs `shutdown` and exits
with the lifetime's code, normally 0.

The window refreshes every 50 ms: it re-reads the switcher snapshot, each camera's link state, the
preview sources, the Follow snapshots, the pending confirmation's expiry and any safety-stop
notices. Recovery is therefore visible without a refresh button. A background loop refreshes NDI
discovery and restarts stopped receivers every five seconds. `OperatorSession.Start` opens the
preview engine and pre-warms perception off the UI thread, then wires the Follow runtime with the
switcher, command service, safety supervisor, Preview frame taps and perception. Shutdown stops the
preview discovery loop, disposes the Follow runtime (stopping and disposing its loops and
perception workers), unsubscribes the screen, disposes the safety supervisor (one `Quit` stop per
Camera inside its 2 s budget), stops the ATEM reader, disposes the camera service and perception,
and shuts the preview engine down inside its bounded teardown wait. If an NDI runtime session was
opened, the app then exits the process with `Environment.Exit` **after** the log is flushed — even
when every destroy call returned — because the runtime can leave the process unable to exit on its
own (research §1). Without a runtime, a normal close returns the lifetime's 0.

## What is tested offline

`tests/ShoresVid.App.Tests/Operator` covers, with fakes:

- four sources in config order; monitors unknown when the switcher is disconnected or has not sent
  Live/Next; the Maki fixed with no shots; the controls heading naming Next; no `Stage`/`Cut` method.
- banner precedence (config > switcher unknown > transition > camera offline > preview missing),
  the exact wording of each state, tile and controls reasons, `last known` labels.
- transitions marking both sources Live and leaving commands to the guard's confirmation.
- a cut rebinding the controls to the new Next, so a command never reaches the camera that just went
  Live.
- a stable `Next == Live` target raising the guard's confirmation.
- a Live command raising the guard's dialog verbatim, Cancel as a no-op, Confirm applying exactly
  the named command, expiry, Shot recall through the port, and a disabled panel never reaching it.
- a safety stop reported with the supervisor's cause and delivery, an undelivered stop carrying the
  transport reason, and a skipped stop staying silent.
- a held move: one immediate absolute nudge, a repeat on the 200 ms interval, a 10 Hz lease renewal,
  release on pointer-up, and no repeat after `LeaseLost`, `NextChanged` or `WentLive`; a stop that
  arrives during a nudge wins over release (no `Released` stop, logged cause) and sends nothing
  further; a Live press raising one confirmation and no repeat.
- a Shot save using the reported position, the optional Shot size defaulting to unset and being
  written to the config and reloaded into the guard, the grid and the guard's shot list reloading
  in place, a saved size retargeting a running Follow through the real guard and runtime on a later
  manual zoom, a writer refusal shown rather than swallowed, and no save when the position is
  unavailable or the panel is disabled.
- the Follow panel replacing the placeholder (the Core logging tests pin the conservative
  250 ms delay, like the declared curve, speed cap and assumed direction, in the **estimated**
  state and logs); Start only on the Camera on Next; Start on Next with
  no confirmation; Next == Live and transition starting through the guard's Live confirmation
  rendered verbatim; Cancel as a no-op; Confirm starting through the Follow runtime without arming
  manual controls; Stop offered for every following Camera including Live-not-Next with no
  confirmation; Stop notice naming the supervisor's cause and delivery; Handoff as two deliberate
  actions with two Cameras following at once; leaving Next/Live clearing the state and showing
  why; the fixed Maki never offered Follow; Following, Lost, **estimated** geometry and plain
  refusal reasons on the panel and tiles; refusal messages for offline Camera, calibration,
  Picture, perception and unknown switcher while manual controls, Previews and Shots keep working;
  and no tuning controls.
- the session constructing the real `FollowRuntime` with the switcher, command service, safety
  supervisor, Preview frame taps and perception; a refused start reaching the real runtime and
  logging `follow.start.refused`; missing models leaving the screen open; and the Follow runtime
  being disposed before the safety supervisor's `Quit` stop.
- a control pressed while a confirmation is open showing the "finish or cancel" notice.
- every control label being a signed raw count and never a direction.
- recovery clearing each banner when its port reports healthy, and a stale picture being removed.
- the window building headlessly with an unavailable config and with four tiles.

Core adds `CameraCommandService.Status(cameraId)` (the `CameraStatus` record) so the screen can read
a camera's link state and last position without a transport; `CameraStatusTests` pins fixed, online
and offline behaviour. No guard policy, transport rule or config schema changed.

## Honest limits

- No ATEM, camera, NDI source or volunteer was available. Everything above is offline behaviour
  tested with fakes. The app was launched with an invalid config and with a valid config pointing at
  `127.0.0.1`; no hardware answered.
- Nothing was assessed at booth distance, and no wording has been read by a volunteer. #8 owns that.
- The banner precedence is a decision made on paper: config error, switcher unknown, transition,
  camera offline, preview missing. If a volunteer cannot act on five banners, #8 should collapse
  them.
- The nudge step sizes remain placeholders, and the Follow/Shot semantics behind the guard are
  untested with a volunteer. The Follow panel has not been run against a Camera or the stage: its
  behaviour is covered offline with fakes; the framing defaults are prototype placeholders, not
  measured tuning; and any estimated geometry is labelled **estimated** rather than claimed as
  measured.
- The screen reads Live from the ATEM's program input; whether the stream follows that input is G8
  in [`companion/gaps.md`](companion/gaps.md), still to be confirmed at the switcher.
