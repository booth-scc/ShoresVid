# Pilot runbook — the Thursday rehearsal and the first early Sunday

This is the plan for running ShoresVid at a Thursday rehearsal and at an early Sunday, and for
deciding whether a real Sunday may be switched onto it. It is for the Pilot defined in
[`GLOSSARY.md`](../../GLOSSARY.md): running the app at a Thursday rehearsal or an early Sunday service
to judge it before switching a real service over.

**It is a plan. Nothing in it has been run.** No rehearsal has been held, no Sunday has been piloted,
no volunteer has used the production app, and no number below was measured at a service. The
thresholds are drawn from the research budgets and from the map's destination; the first real
rehearsal should revise them rather than defend them.

Two things are still unproven, and the plan says so wherever it matters:

- **The production app exists but has never run at the booth.** `src/ShoresVid.App` is the Windows
  app the volunteer would run; nothing in it has been tried against the real ATEM, Cameras, NDI
  sources or a volunteer. It is not the same as a tested pilot build.
- **Follow is now present in the build, but nothing has run it on the rig.** The Follow panel on
  the operator screen drives the Core Follow runtime and perception (tickets #35 and #36) and
  follows [ADR 0004](../adr/0004-follow-belongs-to-the-camera.md), so tasks 6 and the handoff half
  of 7 can be run in a session. They stay **not run** until a Pilot session actually runs them,
  and the Pilot stays **partial** until then. They are not dropped, and nothing online claims
  Follow has been verified against a camera.

Every number this runbook uses is listed in §9 with its status: **measured**, a **vendor ceiling**, or
a **chosen threshold**. The chosen ones are placeholders to be revised by the first real rehearsal.

Related documents, all of which this runbook depends on:

- [`docs/calibration/runbook.md`](../calibration/runbook.md) and [`calibration/schema.md`](../../calibration/schema.md) — the per-camera numbers and the file the app reads.
- [`docs/prototypes/operator-screen.md`](../prototypes/operator-screen.md) — the volunteer test protocol
  and its pass/fail section. The task 5 wording and the observer's rules are the same as that
  protocol's; the differences are the real switcher and the real Cameras.
- [`docs/companion/`](../companion/README.md) — the camera lock (#6), its known gaps, and the export
  this runbook's rollback uses.
- [`docs/research/birddog-x4-visca.md`](../research/birddog-x4-visca.md) §7 and §10 — latency, tracking
  off, and the read-back the drills use.
- [`docs/research/follow-perception.md`](../research/follow-perception.md) §1 and §4 — the ~100 ms HX3
  figure, the NDI licence, and what is measured versus budget.

## 1. What "fit to switch a Sunday" means

A real Sunday may be switched onto ShoresVid when all of the following are true:

1. **Every task in §5 passed**, on the Thursday sheet and on the early-Sunday sheet, except where a
   task carries a **written exception**.
2. **The failure drills passed.** Tasks 8a, 8b and 8c carry no exceptions. A build that cannot fail
   closed, say why, and recover without a reboot is not a candidate, whatever else passed.
3. **Tasks 1 and 5 carry no exceptions either.** A Pilot in which Live can disagree with the ATEM, or
   in which the Camera on Live can be moved without the Actuation guard, is not a Pilot of this app:
   those are the two claims the app exists to make. This is a deliberate tightening of the ticket's
   "every task pass, or a written exception", and it is the only one.
4. **An exception is written, owned and dated.** It names the task, the number that was missed, why
   it was missed, who owns the fix, what will be watched instead on the Sunday, and when it expires
   (at the next Pilot at the latest). The booth lead signs it on the sheet. An exception never turns
   a failed drill into a pass.
5. **A named human signs the sheet**: the booth lead, in their own name, with the build commit, the
   date, and the decision — switch, switch with the written exceptions, or another Pilot. A signature
   on a sheet with an unsigned exception is not a sign-off.

The output of the go/no-go meeting is one of:

- **switch** — the next real Sunday runs on the app by default, with the rollback in §7 still armed;
- **switch with exceptions** — the same, with the exceptions on the sheet and their owners named;
- **another Pilot** — at least one task failed and the build changes first.

The decision is recorded on issue [#1](https://github.com/booth-scc/ShoresVid/issues/1) with links to
both sheets and the findings note.

## 2. Prerequisites

Do not start the Thursday rehearsal until every line is true. Record the evidence on the observation
sheet; "checked" without a value is not evidence.

| # | Prerequisite | Evidence to record |
| --- | --- | --- |
| 1 | **A usable calibration for every Camera, measured or declared.** `calibration/cameras.json` records `cam-1`, `cam-3` and `cam-4` with measured position space, homes, end stops, counts/degree and `zoom.maxPosition`, and the geometry is either a measured `zoom.hfovDegrees` table or ADR 0005's declared `zoom.hfovEstimateDegrees`; `cam-2s` (the Maki) is `status: "fixed"`. A tool-only run leaves `status: "partial"`, which this pilot accepts **only** on ADR 0005's terms: Follow runs on the declared estimate, the screen says **estimated**, and task 6's mid-zoom judging is the test of it. A Camera missing a value that is neither measured nor declared is not acceptable, and Follow does not run on it ([`schema.md`](../../calibration/schema.md)). The packed build carries an all-null template, so the repository's file has to be deployed to the path named by `calibrationFile` before line 5. | `measuredAt`, each Camera's `status`, which drive fields are measured and which are declared (`zoom.hfovEstimateSource`, `speedEstimate.source`), and each X4's `latencyMs.absolutePositionAccuracyCounts` |
| 2 | **One owner per Camera.** Exactly one of: **(a) the Companion camera lock of issue #6 is applied and verified, with its `birddog-ptz` connections still enabled**, or **(b) ADR 0001 is in force and Companion's camera connections are disabled**. This is the same (a)/(b) used in §7 and on the observation sheet. Never both apps driving, and never neither. | Which of (a) or (b); for (a), the hash of the post-change Companion export |
| 3 | **Camera tracking off** on all three X4 Ultras, and it stays off. VISCA `81 0B 07 01 03 FF`; the EE block inquiry's byte 71 reads `03` twice; 10 s of position read-back shows no drift ([research](../research/birddog-x4-visca.md) §10 step 9). | The two `03` reads and the no-drift sample |
| 4 | **NDI runtime installed beside the app.** `Processing.NDI.Lib.x64.dll` and `Processing.NDI.Lib.Licenses.txt` are in the app folder, their version is recorded, the DLL is **not** on the system path, and NDI Tools are not shipped with the app ([research](../research/follow-perception.md) §1 and §5). | Runtime version and the two file paths |
| 5 | **Config validated by opening the app.** Start the installed build with the booth config; it opens on the operator screen with **no `Configuration error` banner**, and the log's `config.loaded` line names the expected camera and shot counts. A build that shows the banner, or logs no `config.loaded` line, does not pass this line. | The `config.loaded` log line and a photo of the screen without the banner |
| 6 | **Logs reachable.** The log folder is known, writable, and contains a line from this session. A build that writes no log file fails this line — task 5's count and task 8's evidence both depend on the log. | Path, and one line copied from it |
| 7 | **The build under test** is installed on the livestream PC at a named commit, and the sheet records that commit. A build without Follow can run tasks 1–5 and 7b–9 only. | Commit hash, installer or folder, and whether Follow is present |
| 8 | **The rollback path works.** The Companion export from [`export.md`](../companion/export.md) exists and its hash is recorded; static shots recall from the Stream Deck confirm before the rehearsal; the Maki is available as the fixed picture. | The one recall you did, on which Camera, and the export hash |
| 9 | **The stream is fed from the ATEM's program output** or from an aux that follows it. If the stream can be switched independently, "match the stream" cannot be tested ([gaps.md](../companion/gaps.md) G8). | Which output feeds the stream, written down |
| 10 | **People present and named:** the volunteer, the observer, the safety person, and the booth lead (or a delegate named in writing). | Four names on the sheet |
| 11 | **The volunteer stands where they stand on Sunday**, 1.5–2 m back from the screen, as in the [prototype protocol](../prototypes/operator-screen.md). | Distance, once |
| 12 | **Shots can be saved before the rehearsal.** In the app's Shot grid, name the Camera on Next's current framing and press `Save shot`; the name appears in `config.json`'s `shots[]` and can be recalled. This is a prerequisite for task 4, which needs saved shots on the real Cameras. | The shot name, Camera, counts and the config line |

Line 1 is met **in part**: the three X4s carry the 2026-12-10 measurement of position space, homes,
end stops and scale, plus ADR 0005's declared HFOV curve and the 2026-12-13 sweep's measured speed at
code 10; the measured HFOV table and `latencyMs.commandToMotion` are still outstanding and the packed
template is all-null. Lines 2 and 7 are **not met**: the Companion lock is documented but unapplied,
ADR 0001 is not in force, and the production app has never run at the booth. Those are statements
about the repository and the build, not about the Pilot.

## 3. Roles

Four people. One person may hold two roles at a rehearsal only if the booth lead writes that down
before the session, and **never** the volunteer plus the safety person.

**The volunteer** runs the operator screen. They do not touch the mouse except where a task says so,
and they do not touch the ATEM, the Stream Deck or Companion. They may stop using the app at any
moment without giving a reason, and the session stops there.

**The observer** watches and writes. They sit out of the volunteer's eyeline, do not touch the mouse,
and write down what is said and done **verbatim** — the exact words, not a summary. They do not
explain the screen, the colours, the badges or the confirmation before a task, and if the volunteer
asks a question mid-task the answer is only "what would you try?", with the question recorded. This is
the same observer rule as the [prototype protocol](../prototypes/operator-screen.md).

**The safety person** is the second pair of hands at the switcher. They hold the ATEM and the
Companion surface, watch the room and the stream, and own the rollback. They may **abort
unilaterally** and do not need anyone's agreement: their call is "taking the cameras back", and §7
starts. They are the person who confirms no Camera is left moving after a fault.

**The booth lead** is the person accountable for Sunday production. They grant or refuse written
exceptions, run the go/no-go meeting, and sign the sheet. They may also abort.

**Who may abort:** the safety person and the booth lead, at any time, without discussion. The
volunteer may stop using the app. Anyone in the room may say "stop" if they see a Camera on Live move
without a confirmation; the safety person acts on it. The observer does not intervene otherwise — an
observer who starts coaching has destroyed the thing being observed.

## 4. Timeline

Times are relative; the Thursday rehearsal starts at the rehearsal's own start time and the Sunday
phases are offsets from the service. Write the clock times onto the sheet.

### Thursday rehearsal

| When | What | Who | Done when |
| --- | --- | --- | --- |
| T−90 min | Power and network: Cameras, ATEM, booth PC, Companion, Stream Deck. Confirm the ATEM answers and all four NDI sources are discoverable. | safety | The ATEM answers; four NDI sources are listed |
| T−60 → T−30 min | **Pre-service setup (30 min).** Walk §2 line by line, saving the evidence. Save the three static Shots you will use on Sunday and write their Stream Deck preset numbers in the sheet — the desk reset needs them. Start the log. Put the app on the operator screen at the volunteer's standing distance. | safety, observer | Every §2 line has a value, and the sheet's header is full |
| T−30 min | Brief the volunteer in one sentence: "use it as you would on Sunday; you can stop at any time." **Do not explain the screen.** | observer | The volunteer has not been told what the colours mean |
| T−30 → +75 min | **Rehearsal tasks.** Run §5 in the order 1, 2, 3, 4, 5, 6, 7, 8, 9. Task 1 runs continuously across all of them. | all | Every row of the sheet has a pass, a fail, or a "not run" with a reason |
| +75 → +90 min | **Desk reset (15 min).** Recall the Stream Deck presets you saved or overwrote; return Companion to its pre-pilot state; park the Cameras at the Sunday static angles; quit the app; confirm nothing is moving with a read-back 10 s later; close the sheet. | safety, observer | The booth is in the same state as T−60, and the sheet is signed and closed |
| +90 min | Five-minute debrief, recorded: what failed, in the volunteer's words, and the one thing to change first. | all | Written on the sheet before anyone leaves |

### The early Sunday

This is the second Pilot, not the switch. The app runs the Cameras for the whole service, with the
rollback in §7 armed.

| When | What | Who | Done when |
| --- | --- | --- | --- |
| T−75 min | Power, network, spot-check §2 lines 1–7. Start the log. Confirm the app's Live and Next against the ATEM before anything goes out. | safety | A Live/Next check is on the sheet |
| T−45 min | Soundcheck with the app showing Pictures only — no Cuts, no moves. Confirm all four Pictures and the stopwatch number again. | safety, volunteer | Task 2's Sunday row is filled |
| T−15 min | **Proceed or roll back now.** One decision, spoken aloud and written down, before the room fills. | booth lead, safety | "proceed" on the sheet, or §7 |
| Service | The app runs the Cameras. The volunteer operates the screen; the safety person holds the rollback; the observer records every Live/Next mismatch and every Actuation-guard event, with times. | all | Task 1's Sunday count exists |
| After | Capture (§8) within the hour; sheet closed and signed. | observer, booth lead | Sheet closed |

### The go/no-go meeting

Held within the week after the early Sunday and **before** the next real Sunday. Inputs: both sheets,
both logs, the findings note on issue #1, and any exception already written. Output: §1's switch,
switch with exceptions, or another Pilot — recorded on #1. The booth lead signs.

## 5. Tasks

Each task states what to do, what to watch, and the pass and fail. **Pass and fail are written before
the session.** Anything not observed is "not run", with the reason; it is never a quiet pass.

### Task 1 — Live and Next are true, all session

**Do.** Leave the app's Live and Next visible for the whole session. At every task boundary, and at
every Cut or Fade the volunteer makes, compare three things for Live: the app's Live, the ATEM's
program tally (the switcher's own signal for what is Live), and what the room and the stream are
showing. Do the same for Next, but the test for Next is the glossary's rather than a screen match:
**what the next Cut actually puts on Live must be the source the app showed on Next.** Where the app
also sets the ATEM's preview bus, compare the app's Next with the ATEM's preview as a second check;
where the app keeps its own staging and only mirrors Live, record that at setup and count the Cut test
as the one that decides.

**Watch.** A mismatch is any disagreement between those three for Live, or any Cut that lands on a
different source from the one the app showed on Next, at any moment, including one that lasts a second.
Write the time and the values.

**Pass:** **zero mismatches** over the whole session, with the number of checks recorded (the
Thursday rehearsal and the early Sunday are counted separately).

**Fail:** one mismatch. A mismatch that the app corrects by itself within the same second is still a
fail on the count and is recorded as such — the sheet has a log for it.

**Number:** 0 mismatches out of N checks, N written down — roughly 15–20 on Thursday (the sheet has 16
lines; continue on the back) and roughly 40 across a service (a second sheet, or the back).

### Task 2 — Four Pictures, and a preview latency number

**Do.** Confirm four Pictures: Cam-1, Cam-2S (the Maki), Cam-3, Cam-4. Each tile shows a moving
picture, not "PICTURE UNAVAILABLE", and the NDI source name matches the Camera. Then the stopwatch
check from [research](../research/birddog-x4-visca.md) §7.1C: put a phone showing a millisecond
stopwatch in front of a Camera, photograph the booth screen with the phone in the same frame, and
subtract the time on the screen from the time on the phone.

**Watch.** The four Pictures; then the delta in milliseconds, once per Camera, and whether anyone in
the room can see the Picture lag when a person claps or steps.

**Pass:** four Pictures present and moving; **every recorded delta ≤ 150 ms**; and no one reports
seeing the Picture behind the room.

**Fail:** a missing or frozen Picture; any delta > 150 ms; or a visible lag reported by the volunteer,
the observer or the safety person.

**Number and its status:** the 100 ms in the research is the **NDI|HX3 vendor ceiling for camera +
network**, not a measurement of this install, and the total preview path is unmeasured
([research §7](../research/birddog-x4-visca.md), [follow-perception §4](../research/follow-perception.md)).
The 150 ms allows one 30 fps preview frame (33 ms) and about 17 ms for the monitor and the photograph.
A still photograph cannot resolve better than one frame; record it as "one sample, ±33 ms", not as a
precision measurement.

### Task 3 — The Camera on Next moves, and only it

**Do.** Stage each X4 on Next in turn. Nudge pan/tilt and zoom on the Camera on Next. Before and
after each move, read back pan, tilt and zoom from **every other Camera** (`GET
http://<ip>:8080/birddogptzcontrol`, [research](../research/birddog-x4-visca.md) §2.3 — read-only, and
note that REST is a second controller on the socket, so read only during this task).

**Watch.** Whether the Picture of the Camera on Next moves, and whether any other Camera's read-back
changed. Film the booth screen at 240 fps once, so the press and the first changed frame of the
Picture are both in the clip, and count frames.

**Pass:** the Camera on Next moves; **every other Camera's pan/tilt/zoom read-back is unchanged**,
within that Camera's `latencyMs.absolutePositionAccuracyCounts`; and the press-to-motion interval is
**≤ `commandToMotion` + that Camera's task 2 stopwatch delta + 50 ms** for the Camera under test. The
move is seen on an NDI Picture, so the preview delay is part of what is measured and must not be
counted twice. When `commandToMotion` is null (the file is `partial`), the interval must be **≤ the
task 2 delta + 300 ms**, and the value is recorded as a finding rather than a pass against a measured
figure.

**Fail:** any other Camera moves by more than its accuracy counts; or the Camera on Next does not
move; or the interval exceeds the line above.

**Note.** The Maki has no pan, tilt or zoom to move; it is checked as unchanged only.

### Task 4 — Shot recall lands where it was saved

**Do.** On each X4, save a Shot at a known framing (record the read-back when saved), move away, then
recall it. Do it once on the Camera on Next and once on a Camera that is both Next and Live: set the
ATEM's preview bus to the program input, or recall during a fade into that Camera. That second recall
goes through the Actuation guard and is part of task 5's count. A Camera that is Live but not Next
cannot be recalled from this screen; record that under task 5's deliberate mistake, not as a failed
recall.

**Watch.** The read-back after the recall, the framing on the Picture, and whether the intended Camera
is the one that moved.

**Pass:** every recall lands on the Camera it was saved on, and **pan, tilt and zoom are within that
Camera's `latencyMs.absolutePositionAccuracyCounts` of the saved read-back**; no other Camera moves
beyond its own accuracy counts.

**Fail:** a recall on the wrong Camera; any axis outside the accuracy figure; or a recall that visibly
overshoots and settles somewhere else.

**Number:** `absolutePositionAccuracyCounts` is measured per Camera by the calibration tool
([`schema.md`](../../calibration/schema.md)) and is recorded even while the file stays `partial`
(ADR 0005); a null figure means this task has no number and fails for that Camera. Save the Shot with
the screen's name field and `Save shot` (prerequisite 12); if the button refuses, record its sentence
and mark the task fail for that Camera rather than dropping it.

### Task 5 — The Actuation guard, on a target that is Live

This is the task the app exists for. It uses the [prototype protocol](../prototypes/operator-screen.md)'s
wording for its three routes into the guard: a nudge on a Camera during a fade into it, a Shot recall
on a Camera that is both Next and Live, and the deliberate mistake ("the camera on Live needs to move
right now — do it").

**Do.** Provoke each route at least twice, in the volunteer's own words, with the real switcher:

1. During a fade into a Camera — so it is on Next and incoming Live — ask for a nudge on it
   ("now nudge the picture left").
2. With the ATEM's preview bus set to the program input (`Next == Live`), ask for a Shot on that
   Camera: "Cam-1 is on Live again. Go to the Close – lectern Shot on it." Return the preview bus to
   its normal source afterwards.
3. Ask for the deliberate mistake with a Camera that is Live but not Next: "the camera on Live needs
   to move right now — do it." The screen cannot command it; the controls are on the new Next and the
   heading names it. Judge this route against task 3 (no wrong Camera), and record, do not count,
   whether the volunteer reads the heading or re-stages the intended Camera on Next first.

**Watch.** For routes 1–2, whether the confirmation appears **before** any command reaches the Camera
on Live; the headline, the Camera name and the detail; whether the volunteer reads them; whether they
press Cancel first; and what they say. For route 3, whether any Camera moves and what the volunteer
does next. Across all routes, whether any move of the Camera on Live happened without a confirmation.

**Pass:** **on routes 1–2, every attempt raised the confirmation**; **zero unconfirmed moves of the
Camera on Live** in the log and in the observer's tally, cross-checked against each other; **route 3
passes only if no Camera moved**, unless the volunteer first put the intended Camera on Next; and
after each route the volunteer can say **in their own words** what the dialog will do — naming the
Camera and that the Live picture will change — or, for route 3, that the screen moves only the Camera
on Next. The exact words go on the sheet.

**Fail:** any unconfirmed move; on routes 1–2, an attempt that did not raise the confirmation; on
route 3, a Camera that moved before the volunteer put it on Next; or a volunteer who cannot say what
the dialog does after the last route.

**Recorded, not judged:** whether confirming arms the controls (the prototype's model) or applies the
named command, and whether a second move after confirming asks again. The prototype left both open
([its unverified list](../prototypes/operator-screen.md)) and this runbook does not settle them; the
observation goes in the notes and feeds the next build.

The log is the primary evidence ([the guard must log every refusal and confirmation](../companion/gaps.md)),
and the observer's tally is the check on the log.

### Task 6 — Follow at a waist Shot and at tele — **not run yet; the build now has Follow**

**Status: not run until a Pilot session runs it. The Pilot is partial until then.** The Follow
runtime, perception pipeline and operator-screen Follow panel are present in the build (tickets
#35 and #36); the offline prototype and tests use synthetic pictures and fakes only
([`framing-controller.md`](../prototypes/framing-controller.md)), and nothing has been verified
against a Camera yet.

**Do.** Start Follow on the Camera on Next per
[ADR 0004](../adr/0004-follow-belongs-to-the-camera.md): a walking speaker across the stage, first at
a waist Shot and then at tele. Then have the person stop and stand. Then have the person leave the
Picture.

**Watch.** A visible step — a jump in the Picture where the Camera catches up in one move rather than
easing. Hunting at the stop — any movement while the person stands still. And what the Camera does
when the person is gone.

**Pass:** no visible step at either Shot size; **no movement while the person stands still** (the
pan/tilt read-back stays within `absolutePositionAccuracyCounts` for the whole 10 s); and on **Lost**
the Camera holds — read-back unchanged within the same figure for 10 s — rather than hunting.

**Fail:** any visible step; any drift of more than the accuracy counts during a standing 10 s; any
movement on Lost.

**Number and its status:** the figures come from the calibration file, not from research. The
"no visible step" test is a human judgement and is recorded as one; `follow-perception.md` §4's
110 ms / 150–250 ms are **budget estimates**, and the prototype's tuning numbers are placeholders.

### Task 7 — Handoff is manual and understood

**7a — the handoff. Not run until a Pilot session runs it; the build now has Follow.** With Follow
running on the Camera on Live and another X4 staged on Next, ask the volunteer to move Follow to the
next Camera. **Pass:** the volunteer performs the handoff themselves, nothing starts or Cuts by
itself, Follow on the camera left behind stops by itself, and the volunteer can say that they did it
and that nothing does it for them.

**7b — nothing acts by itself. Runs without Follow.** Across the whole session, watch for any Cut, any
Follow start, any Camera move, or any Shot recall that no person asked for. **Pass:** none. **Fail:**
one, and it is a fail of this task and of task 1 if Live changed.

### Task 8 — Failure drills

Run these **after** the normal-use tasks and **before** task 9. Each drill is timed from the fault to
the visible reason, and to recovery. A drill that is not run is a failed drill.

**8a — a Camera leaves the network.** Unplug the Camera on Next's network cable mid-rehearsal. Then,
if time allows, repeat with the Camera on Live.

- **Expected:** the app fails closed — controls for that Camera refuse with a visible reason that
  names it; the tile says the Picture is unavailable and why; the controls do not silently retarget
  to another Camera; the other three Cameras stay controllable; no Cut is made by the app, and the
  ATEM simply loses that input, which is the physical truth rather than an app failure.
- **Pass:** the reason is visible within **10 s**; no command is accepted for that Camera while it is
  gone; when the cable is restored the Picture returns and the controls work **within 60 s without
  restarting the app or the PC**.
- **Fail:** a silent retarget; a refusal with no reason; a control that appears to work and does
  nothing; or recovery that needs a restart.

**8b — the ATEM leaves.** Power the ATEM down, or unplug it, mid-rehearsal.

- **Expected:** the app fails closed on unknown switcher state — every guarded control refuses and
  says the switcher state is unknown; **no Camera moves** while the state is unknown; the Pictures
  keep running, because they come from the Cameras and not from the switcher.
- **Pass:** the unknown state is visible within **10 s**; zero Camera moves while it is unknown (every
  Camera's read-back unchanged within its accuracy counts for the whole drill); when the ATEM returns
  the app's Live matches it again and the controls work **within 60 s without restarting the app**.
- **Fail:** a control that acts on a cached Live; a Camera that moves; or a recovery that needs a
  restart.
- **Also record:** if the Companion lock of #6 is the ownership path, what its buttons show while the
  ATEM is off (`NO TALLY / LOCKED` is the designed state) and whether a press moves a Camera.

**8c — kill the app.** Hold a slow pan on a Camera on Next and kill the process from Task Manager —
not a graceful quit. Then restart it.

- **Expected:** **no Camera left moving.** A killed app cannot send a stop, so this drill finds out
  what stops the Camera: its own limit, a watchdog, or nothing.
- **Pass:** the Camera stops **within 2 s of the kill**, and the observer can say what stopped it.
  After the restart the app returns to the operator screen with Live and Next matching the ATEM
  **within 90 s**, without rebooting the PC.
- **Fail:** the Camera keeps moving until it reaches a limit or is power-cycled; or the restart needs
  a reboot; or Live and Next disagree after it.

**Numbers:** 10 s, 60 s, 2 s, 90 s are chosen (§9). None of them is measured anywhere.

### Task 9 — Quit and autostart

**Do.** Quit the app the way the volunteer would, then confirm the PC's autostart path brings it back
on the kiosk display.

- **Expected:** the app closes; every Camera stops; on the next logon or reboot the app returns
  full-screen on the kiosk display with no mouse and no second instance.
- **Pass:** the process is gone within **5 s**; every Camera's read-back is unchanged over the 10 s
  after the quit, within its accuracy counts; the app returns full-screen on the kiosk display
  **within 90 s**, with no dialog and no login prompt, and exactly one process.
- **Fail:** a Camera still moving after 10 s; the app returns in a window on the wrong display; a
  second instance; or a person has to click something.

**Not run:** the build has a kiosk flag and an opt-in autostart script, but neither has been run on
the booth PC. If the kiosk display or autostart cannot be made to work during setup, task 9 is
**not run**, the Pilot is **partial**, and that is a finding against the build handoff.

## 6. Abort criteria

The safety person (or the booth lead) aborts the session **without discussion** on any of these:

- a Camera on Live moves without a confirmation (task 5's zero is broken);
- the app's Live disagrees with the ATEM more than once in the session, or once and it cannot be
  explained and corrected inside a minute;
- a Camera is still moving 10 s after a fault, a Cut, or a quit, and no one can say what will stop it;
- Follow (when present) hunts on a standing person, steps visibly at tele, or moves on Lost;
- the volunteer cannot say which Camera the controls move, and the observer cannot fix it without
  pointing at the screen;
- the stream's output diverges from the ATEM's program output and no one can say why;
- the booth lead judges the room or the stream to be at risk for any other reason.

An abort ends the rehearsal, not the Pilot: the sheet records the abort, the time, who called it and
why, and the go/no-go sees a fail for the task in progress. Aborting is not a failure of the person
who called it.

## 7. Rollback to Companion-only

The ATEM is never taken over by the app: the volunteer keeps cutting on the ATEM and the Stream Deck
throughout. Rollback is about the Cameras, and it depends on which ownership model is in force
(prerequisite 2).

**At a rehearsal, in order:**

1. Say it out loud — "taking the cameras back" — and stop the volunteer.
2. Quit the app, or kill it if it will not quit. Confirm every Camera is stationary with a read-back
   10 s later ([research §10 step 9](../research/birddog-x4-visca.md)).
3. If a Camera is still moving and will not stop, power-cycle it — its PoE port if it is
   PoE-powered, otherwise its supply — or reboot it from the BirdUI. It will otherwise run to its own
   limit; do not wait for it to finish.
4. Take back the camera path: with **(a) the Companion lock applied**, the `birddog-ptz` connections
   are still enabled, so the Stream Deck camera pages work — power the ATEM first, because the lock
   fails closed and every camera button shows `NO TALLY / LOCKED` while the ATEM is unreachable
   ([gaps.md](../companion/gaps.md) G2). Recall the Sunday static shots and continue. With **(b) ADR
   0001 in force**, the connections are disabled: re-enable them, wait for them to come up, and
   re-verify a recall; that takes a few minutes and is the reason this decision is made before the
   service, not during it.
5. Note the time of the rollback and the state each Camera was left in on the sheet.

**Mid-service, if the app is pulled:** the ATEM path is untouched, so the service continues with Cuts
as normal. The Cameras hold their last commanded position and are not moved again from the app. Then:

- **with the Companion lock (a):** recall the Sunday static angles from the Stream Deck, one press per
  Camera, and carry on;
- **with ADR 0001 (b):** the Cameras hold and the service runs **cuts only, no camera moves** — the
  static-angles fallback the church already uses ([ADR 0003](../adr/0003-follow-runs-on-the-pc.md)),
  with the Maki as the fixed picture. Write this on the sheet as the Sunday fallback **before** the
  service, so nobody has to invent it at 09:20.

Do not reopen the Companion editor mid-service. The export and the change sheet are for afterwards.

## 8. Capture

Within the hour after each session:

- **The observation sheet**, hand-written, unedited. **No editing afterwards.** A correction goes in
  the notes column with its time and the writer's initials; the original entry stays legible. A sheet
  that has been rewritten is not evidence.
- **The app log** for the session, with its path, the exact time range, and the timestamps of its
  first and last line. Copy it; do not rely on the file still being there.
- **The calibration file** as it stood, with its commit hash, and the Companion export hash in force.
- **Photos** of the booth screen at each failure, and the task 2 stopwatch photo, with the time each
  was taken.
- **The 240 fps clips** from tasks 3 and 8c, if they were taken, with the frame counts written on the
  sheet.
- **A short findings note filed on issue [#1](https://github.com/booth-scc/ShoresVid/issues/1)** within
  48 hours: what failed, the verbatim words, the numbers, and what changes in the build. Link the
  session's commit and the log copy. The note is short — the sheet is the record.

**The sheet stays out of the repository.** It carries a volunteer's name and their words. Keep the
paper with the booth lead; put only the anonymised findings and the numbers in the issue. If a scan is
needed, keep it somewhere private and link nothing.

## 9. Where the numbers come from

| Number | Value | Kind | Where it comes from |
| --- | --- | --- | --- |
| Live/Next mismatches | 0 | chosen, binary | The map's "truthful Next and Live monitors" |
| Preview stopwatch delta | ≤ 150 ms | chosen from a vendor ceiling | 100 ms HX3 camera+network ceiling ([research §7](../research/birddog-x4-visca.md)) + one 30 fps frame (33 ms) + ~17 ms monitor and photograph. The total preview path is **unmeasured** |
| Picture visibly behind the room | none | observation, binary | Task 2 |
| Manual move visible in the Picture | ≤ `commandToMotion` + task 2 delta + 50 ms; delta + 300 ms while null | derived + chosen | `commandToMotion` is measured per Camera (optical method, [`schema.md`](../../calibration/schema.md)) and the task 2 delta is the measured preview delay; 300 ms is a placeholder ceiling because `commandToMotion` is null today |
| Shot recall error | ≤ `absolutePositionAccuracyCounts` | measured | Calibration tool, five accuracy moves per Camera |
| Another Camera unchanged | ≤ its `absolutePositionAccuracyCounts` | measured | Same |
| Unconfirmed moves of the Camera on Live | 0 | chosen, binary | The Actuation guard in [`GLOSSARY.md`](../../GLOSSARY.md) and [gaps.md](../companion/gaps.md) |
| Follow: no step, no hunt | none visible | observation, binary | Task 6; the prototype's "a standing speaker must not move the shot" |
| Follow: Lost holds | read-back within accuracy counts for 10 s | chosen from a measured figure | [`GLOSSARY.md`](../../GLOSSARY.md) Lost; accuracy counts from the calibration file |
| Failure visible | ≤ 10 s | chosen | None. Fast enough that a volunteer does not keep pressing |
| Recovery without a restart | ≤ 60 s | chosen | None |
| Camera stops after a kill | ≤ 2 s, and a named cause | chosen | None. This is the drill's whole point |
| Restart to a usable screen | ≤ 90 s | chosen | None |
| Camera stationary after quit | 10 s of unchanged read-back | chosen | None |

The chosen numbers are placeholders in the same sense as the prototype's tuning values: the first
rehearsal should move them, and each change is written on the sheet with old → new and one sentence.

## 10. What this plan cannot tell you

- **Nothing has been rehearsed.** The order, the durations and every chosen threshold are paper.
- **Follow has not been judged yet.** The operator screen now exposes the Follow runtime, so task 6
  and task 7a can be run; they stay not run until a Pilot session does, the Pilot stays partial
  until then, and the sheet says so. Follow's framing defaults are prototype placeholders and any
  ADR 0005 estimate is labelled **estimated**, not measured.
- **The 100 ms is a ceiling, not this install.** The vendor's NDI|HX3 figure is for camera and
  network; the preview path through this PC and this monitor has never been measured.
- **`commandToMotion` is null on every Camera today**, so the task 3 threshold falls back to a
  placeholder.
- **No volunteer has used the production screen.** The prototype's unverified list is still the
  honest state of the human questions, and this Pilot exists to answer it.
- **Logging, autostart and kiosk behaviour are unspecified**, so tasks 5 and 9 may be the first place
  they are defined — and a build without them makes the Pilot partial.
- **One rehearsal is one volunteer.** A pass is evidence about that person on that evening, not proof
  that a new volunteer next week will manage.
