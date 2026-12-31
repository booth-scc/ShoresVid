# The operator screen when things fail

Companion page: [`operator-screen.md`](operator-screen.md). This is a walkthrough of each failure
state, the exact wording the screen shows, and how it clears. The wording is provisional: no
volunteer has read it, and #8's protocol may change it.

The rule is **fail closed and visible**. There is no stale tally shown as truth, no control that
silently does nothing, and no banner the volunteer cannot act on.

## One banner, in this order

Only one primary banner is shown at a time. The order is explicit and covered by
`FailureBannerTests`:

| Priority | State | Where the rest of the state lives |
| --- | --- | --- |
| 1 | Config error | Whole screen; the app refuses to actuate |
| 2 | Switcher unknown (connecting / disconnected / not reported) | Monitors say `state unknown`; no LIVE/NEXT badges |
| 3 | Switcher transition | Banner; both sources carry LIVE on their tiles |
| 4 | Camera offline or connecting | That camera's tile; its remembered position says `last known` |
| 5 | Preview missing / no frames | That tile's labelled placeholder |
| — | Follow unavailable or stopped | The Follow panel row, the tile's Follow line and the notice line; never a banner |

A lower-priority state does not replace a higher one. A camera can be offline and a preview missing
at once; the camera banner wins, and the tile still shows both facts.

## 1. Config error

**Cause.** The file is missing, unreadable, not JSON, has a bad field, or the calibration file is
missing. The app starts no switcher, camera service or preview engine.

**Banner**

> **Configuration error — nothing can be moved**
>
> The app cannot run from “`C:\ProgramData\ShoresVid\config.json`”. `config.switcher.port-invalid`:
> switcher.port 70000 is outside 1–65535.
>
> **Fix the named field in that file, then restart ShoresVid. The Stream Deck is unaffected.**

The detail names the path and every error's stable code plus its message; the message names the
JSON field. There are no tiles, no controls and no Live/Next sources, because there is no validated
config to draw. Calling any command is refused with
*The config file is invalid, so nothing can be moved.*

**Clears.** Only by fixing the file and restarting. This is not a runtime recovery.

## 2. Switcher unknown

ShoresVid will not guess Live or Next. All three causes say `state unknown — switcher not
connected` on both monitors and remove every LIVE/NEXT badge.

**Connecting**

> **Switcher connecting — Live and Next are unknown**
>
> ShoresVid is opening a session with the switcher. Nothing on the monitors is current.
>
> **Wait for it to answer. If it does not, use the Stream Deck.**

**Disconnected**

> **Switcher disconnected — Live and Next are unknown**
>
> The switcher is not responding, so ShoresVid will not guess what is Live.
>
> **Use the Stream Deck. ShoresVid reconnects by itself when the switcher answers.**

**Connected, but Live and Next have not arrived**

> **Switcher state unknown — Live and Next have not arrived**
>
> The switcher answered but has not reported both Live and Next, so nothing here is current.
>
> **Wait a moment. If it persists, use the Stream Deck.**

In all three, the control heading says *Controls wait for the switcher* and the panel's reason is
*The switcher's Live and Next are unknown. Controls wait until it reconnects.* (or the connecting
sentence). Every button is disabled. Pressing a command path shows the reason; nothing is sent.

**Clears.** The next refresh that sees a usable snapshot. There is no refresh button; the window
re-reads every 50 ms.

## 3. Switcher transition

During a fade or a cut in progress the ATEM reports two inputs Live. The screen marks **both**
tiles LIVE and says so on both monitors.

**Banner**

> **Switcher changing source — Cam-1 and Cam-3 are both Live**
>
> A transition is in progress. Both sources are Live until it finishes, so a command on the incoming
> Camera asks for confirmation.
>
> **Wait for the transition to finish, or confirm the move deliberately.**

Each monitor carries an amber note: *BOTH SOURCES ARE LIVE — Cam-3 is also Live until the
transition finishes.*

The controls stay enabled during a transition, unlike the loss-of-truth states: the guard treats
both Live sources as Live, so a command on the incoming Camera (the one on Next) raises its
confirmation rather than being silently blocked. This is the ticket's "both sources are treated as
Live" rule; the prototype's one-confirmation Live move is not used.

**Clears.** When the switcher reports the transition finished and has re-sent both inputs.

## 4. Camera offline or connecting

The banner names the camera the screen should talk about first: the Camera on Next, then the
Camera on Live, then the first configured camera. Other cameras stay on their tiles.

**Offline**

> **Cam-3 is offline — its controls are disabled**
>
> Cam-3's remembered position is labelled last known. No queued move resumes.
>
> **Check the camera's power and network. Use the Stream Deck if you need a cut.**

**Connecting**

> **Cam-3 is connecting — its controls wait**
>
> Cam-3 has not answered yet. No queued move will resume.
>
> **Check the camera's power and network. Use the Stream Deck if you need a cut.**

On the tile: `offline — last known position` or `connecting — controls wait`, and the position line
becomes `last known — pan 400 · tilt 500 · zoom 600 counts`. The controls panel's reason is
*Cam-3 is offline. Its position is last known; no queued move will resume.* (or the connecting
sentence), and every button including Shot recall is disabled. The transport has already dropped its
queue; the screen does not promise that a move will resume.

**Clears.** The camera's next successful conversation moves it back to online and the banner and
`last known` label disappear on the next refresh.

## 5. Preview missing / no frames

A preview has no picture for one of these reasons: the NDI runtime is unavailable, the named source
is not discovered, the receiver is stopped or faulted, no first frame has arrived after three
seconds, or no frame has arrived for two seconds after a picture was showing. The tile always names
the expected NDI source; it never shows black.

**One camera's preview**

> **No picture on Cam-3 — expected NDI source “CAM3 (NDI)”**
>
> Cam-3: no NDI source named 'CAM3 (NDI)'. Check the camera is switched on with NDI enabled, then
> set cameras[].ndiName in config.json to the exact name NDI discovery reports.
>
> **Check that “CAM3 (NDI)” is running and visible to NDI on this PC. Camera controls still work.**

The tile placeholder is one of:

| State | Placeholder |
| --- | --- |
| Source not discovered | `No picture — waiting for NDI source “CAM3 (NDI)”` |
| Receiver faulted | `No picture — “CAM3 (NDI)” failed` |
| Receiver stopped | `No picture — preview not running for “CAM3 (NDI)”` |
| Connecting, under 3 s | `Connecting to “CAM3 (NDI)”…` |
| Connecting, 3 s or more | `No frames from “CAM3 (NDI)” yet` |
| Receiving, no frame for 2 s | `No frames from “CAM3 (NDI)”` |
| No receiver created | `No picture — no preview receiver for “CAM3 (NDI)”` |
| Frame format not drawable | `No picture — the frame was UYVY, which this screen cannot draw` |

**The whole preview module unavailable**

> **Previews unavailable — no camera pictures**
>
> (The preview engine's own sentence, e.g. *Preview unavailable — NDI runtime not found. ShoresVid
> looked for Processing.NDI.Lib.x64.dll in: … Install NDI Tools 6 …*)
>
> **Check NDI Tools and the cameras' NDI output. Camera controls still work.**

Every tile still names its configured `ndiName` even when the module itself is unavailable:
`No picture — previews are unavailable for “CAM3 (NDI)”`. A tile is never a nameless black
rectangle, whether one receiver or the whole runtime is missing.

**No camera on a switcher input**

The monitor shows the input number and `No picture — switcher input 5 has no configured camera`.
This is not a banner: it is a configuration fact, not a live failure.

**Stale frames.** A picture is dropped, not frozen, after two seconds without a frame. The tile
returns to the placeholder and the banner rises. A stale picture could otherwise read as the stage
right now, which is the preview version of a stale tally.

**Clears.** A frame arriving flips the tile back to the picture and clears the banner on the next
refresh. If discovery or a receiver needs a restart, the session's background loop refreshes
discovery and restarts stopped receivers every five seconds; the volunteer does nothing.

## 6. Follow unavailable or stopped

Follow has its own plain reasons on the Follow panel row, the tile's Follow line and the notice
line; it never raises a blocking failure banner. Manual controls, Previews and Shots keep working
when Follow cannot start or stops, so a perception, calibration or Picture fault for Follow does not
take the rest of the screen down.

**Start is refused with the runtime's reason, and nothing is sent, when:**

| Cause | What the screen says (wording from the Follow runtime) |
| --- | --- |
| Switcher unknown, connecting or disconnected | The Follow panel says `The switcher is connecting. Follow waits until Live and Next are known.` or `The switcher's Live and Next are unknown. Follow waits until it reconnects.` Start is not offered; pressing the command path shows the same reason. |
| No Camera on Next, or the Maki is on Next | `No configured Camera is on Next, so Follow has no Camera to start on. A Follow on Live still continues.` or `Cam-2S Maki is a fixed source, so Follow is not available on it.` The fixed source is never offered Start or Stop. |
| Camera offline or connecting | `Refused: Follow on Cam-3 cannot start because the Camera is offline. Nothing was sent.` (or `still connecting`). |
| No reported position | `Refused: Follow on Cam-3 cannot start because the Camera has not reported its position. Nothing was sent.` |
| No calibration, no entry, or a calibration that cannot drive it | `Refused: Follow on Cam-3 cannot start because no calibration is loaded. Nothing was sent.` or the readiness sentence naming every missing field (`not measured: missing mount.inverted, …`). Never reference defaults. |
| No usable Picture | `Refused: Follow on Cam-3 cannot start because the Picture is not receiving frames (no fresh Preview within 2 s). Nothing was sent.` |
| Perception not ready | `Refused: Follow on Cam-3 cannot start because perception is still warming up (WarmingUp). Nothing was sent.` or the named `ModelMissing` / `ModelCorrupt` / `RuntimeUnavailable` / `Faulted` message with the model file and folder; when the models are missing or corrupt the rest of the screen still opens and works. |

A refused start leaves the Camera untouched, starts no perception worker and shows the reason on
the notice line, the Follow row and the tile. The panel row offers Start again so the Volunteer can
retry after the port recovers.

**While Follow is running:**

- **Lost** — the bound person is not in the Picture (or is ambiguous): the panel and tile show
  `Lost — holding the shot and waiting`, the reason, and **estimated geometry** when ADR 0005's
  estimate is in use. Follow holds the pose and zoom with an explicit stop and never adopts a
  different person; it resumes the same identity without a jump.
- **Estimated geometry** — the word **estimated** appears on the panel row and the tile whenever
  the lens curve, zoom direction, speed cap or conservative delay comes from a declared estimate.
  A measured table wins over the estimate with no code change.
- **Stopped by the system or the Volunteer** — the panel and tile clear the Following badge and say
  why (`Follow stopped: …`): the volunteer's Stop, manual pan/tilt, Shot recall, leaving Next/Live
  (`it is no longer on Next or Live after a Cut or staging change`), an offline Camera, an unknown
  switcher, a perception fault, or quit. Queued motion never resumes on recovery.
- **Stop notice** — the notice line names the safety supervisor's cause and the delivery outcome,
  never a cause inferred from the last button:

  > Cam-3 stopped: the volunteer stopped Follow. The camera acknowledged the stop.
  >
  > Cam-3 stopped: the camera is no longer on Next or Live. The camera acknowledged the stop.
  >
  > Cam-3 stopped: perception faulted while following. The stop was not confirmed: no reply to stop.

**Clears.** A usable switcher, an online Camera with a reported position, a fresh Preview frame, a
usable calibration and ready perception allow a fresh Start; a stopped Follow stays stopped until
the Volunteer starts it again. The window re-reads every 50 ms.

## Recovery in one sentence

Each state clears itself when its port reports healthy: the ATEM session resumes, a camera answers
again, a preview frame arrives, or perception finishes warming up. The window is a read model
refreshed every 50 ms; there is no manual refresh, and nothing on screen has to be dismissed.

## Safety stops are not banners

A stop from the safety supervisor is a notice in the controls panel, not a failure banner: it
happened once, and the supervisor says why.

> Cam-3 stopped: the camera's control link went offline. The camera acknowledged the stop.
>
> Cam-3 stopped: the camera went Live. The stop was not confirmed: no reply to stop.

A `Skipped` stop is not shown; nothing moved. The camera-offline banner and tile state are still
driven by the camera port, so an offline stop usually appears beside them. The Follow stop causes
are the same notice path: `VolunteerStop`, `LeftNextOrLive`, `SwitcherUnknown`, `Offline`,
`PerceptionFault` and `Quit` each name the cause and delivery outcome. See
[`safety.md`](safety.md) for the causes and the supervisor's limits.
