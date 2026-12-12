# Pilot observation sheet — printable

One sheet per session: **Thursday rehearsal** or **early Sunday**. Print it, fill it by hand, keep it.
The plan it records is [`runbook.md`](runbook.md); the tasks and their numbers are there, and this
sheet carries only what the observer has to write down.

**No editing afterwards.** A correction goes in the notes column with its time and your initials; the
original entry stays legible.

Tick one of **P** (pass), **F** (fail) or **N/R** (not run) per row. A row with none of the three is
not finished. "N/R" always needs a reason in the notes.

---

## Session

| | |
| --- | --- |
| Session | ☐ Thursday rehearsal  ☐ early Sunday  ☐ other: ____________ |
| Date | |
| Venue and room | |
| Build under test (commit) | |
| Follow in this build? | ☐ yes  ☐ no — tasks 6 and 7a are **N/R**, Pilot **partial** |
| NDI runtime version and path | |
| Config check (command, exit code) | |
| Log path | |
| `calibration/cameras.json` `measuredAt` | |
| cam-1 / cam-3 / cam-4 status | |
| cam-1 / cam-3 / cam-4 `commandToMotion` ms | |
| cam-1 / cam-3 / cam-4 accuracy counts | |
| Camera ownership in force | ☐ (a) Companion lock, connections enabled  ☐ (b) ADR 0001, connections disabled |
| Companion export hash | |
| Stream fed from | ☐ ATEM program output  ☐ aux that follows program  ☐ other: ________ |
| **Sunday fallback, decided before the service** | ☐ (a) recall the static angles from the Stream Deck  ☐ (b) Cameras hold, Cuts only, Maki as the fixed picture |
| Camera tracking off, verified (two `03`, no drift) | ☐ yes — evidence: ______________________ |
| Volunteer stands at (m from screen) | |
| Volunteer | |
| Observer | |
| Safety person | |
| Booth lead | |
| Session start / end | |

**Pre-setup:** static Shots saved for Sunday, and their Stream Deck preset numbers — the desk reset
needs them.

| Camera | Shot name | Stream Deck preset number |
| --- | --- | --- |
| | | |
| | | |
| | | |
| | | |

---

## Tasks

| # | Task | Expected — what a pass looks like | Observed (what happened) | Verbatim words | Time | P | F | N/R | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Live and Next true all session | 0 mismatches out of N checks; N = ____. App Live = ATEM = room and stream; app Next is what the next Cut puts on Live | | | | ☐ | ☐ | ☐ | |
| 2 | Four Pictures, preview latency | 4 Pictures moving, NDI names match; stopwatch delta ≤ 150 ms each; no visible lag | cam-1 ____ ms · cam-2S ____ ms · cam-3 ____ ms · cam-4 ____ ms | | | ☐ | ☐ | ☐ | one sample, ±33 ms |
| 3 | Camera on Next moves; no other Camera | Camera on Next moves; others unchanged within their accuracy counts; press→motion ≤ `commandToMotion` + task 2 delta + 50 ms (delta + 300 ms while null) | interval ____ ms · others: | | | ☐ | ☐ | ☐ | |
| 4 | Shot recall | Lands on the intended Camera; pan/tilt/zoom within accuracy counts; others unchanged | worst axis error ____ counts | | | ☐ | ☐ | ☐ | |
| 5 | Actuation guard on a target that is Live | Routes 1–2: every attempt raised it; **0** unconfirmed Live moves; route 3: no Camera moved unless staged on Next; volunteer can say what it does in their own words | attempts ____ · raised ____ · unconfirmed ____ · log agrees ☐ | | | ☐ | ☐ | ☐ | tally below |
| 6 | Follow: waist and tele | No visible step; no movement while standing (10 s, within accuracy counts); Lost holds 10 s | | | | ☐ | ☐ | ☐ | **N/R without the runtime → Pilot partial** |
| 7a | Handoff, manual | Volunteer moves Follow themselves; nothing acts by itself; the Camera left behind stops | | | | ☐ | ☐ | ☐ | **N/R without Follow** |
| 7b | Nothing acts by itself | No Cut, Follow start, move or recall that nobody asked for | | | | ☐ | ☐ | ☐ | |
| 8a | Camera network unplugged | Reason visible ≤ 10 s; no command accepted; no retarget; other 3 controllable; back ≤ 60 s, no restart | reason at ____ s · recovered at ____ s | | | ☐ | ☐ | ☐ | ☐ on Next  ☐ on Live |
| 8b | ATEM down | "Switcher state unknown" ≤ 10 s; **0** Camera moves; Pictures keep running; back ≤ 60 s, no restart | shown at ____ s · moves ____ · recovered at ____ s | | | ☐ | ☐ | ☐ | Companion buttons: |
| 8c | App killed mid-move | Camera stops ≤ 2 s **and** the cause is named; restart to a usable screen ≤ 90 s; Live and Next true again | stopped at ____ s · cause: ________ · restart ____ s | | | ☐ | ☐ | ☐ | |
| 9 | Quit and autostart | Process gone ≤ 5 s; Cameras still for 10 s; back full-screen on kiosk display ≤ 90 s; one process | process gone ____ s · back ____ s | | | ☐ | ☐ | ☐ | no autostart → N/R, partial |

**Task 5 tally** — every attempt, in the volunteer's words. Routes 1–2 are the confirmation checks;
route 3 is a wrong-camera check (a Camera that is Live but not Next), judged against task 3.

| # | What they did | Guard raised? | Confirmed? | What they said it would do |
| --- | --- | --- | --- | --- |
| 1 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |
| 2 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |
| 3 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |
| 4 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |
| 5 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |
| 6 | | ☐ Y ☐ N | ☐ Y ☐ N ☐ Cancel | |

Task 5 questions afterwards, in this order, without leading — the same seven as the
[prototype protocol](../prototypes/operator-screen.md), plus the last:

- "What did the red screen mean? What about the blue one?"
- "When the warning appeared, what did you think you had done?"
- "Which camera were the arrows moving? How did you know?"
- "Was anything too small or too far away to read from where you stood?"
- "If you wanted to move the camera that is on Live, what would you do?"
- "What did the word Follow mean to you? When would you expect it to stop?"
- "Was there anything on screen you expected to be a button that was not?"
- "Where does the switcher end and the app begin, for you?"

---

## Live/Next check log

One line per check (task 1). A mismatch is any disagreement between the three Live columns, however
brief, or a Cut that lands on a different source from the one the app showed on Next. Leave the ATEM
Next column blank if the app keeps its own staging and does not set the ATEM's preview; continue on
the back if you run out of lines.

| Time | App Live | ATEM Live | Room and stream | App Next | ATEM Next (blank if n/a) | Match? |
| --- | --- | --- | --- | --- | --- | --- |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |
| | | | | | | ☐ Y ☐ N |

Total checks ____ · mismatches ____

---

## Abort record

| Time | Called by | Why, in their words | What was done | Task in progress |
| --- | --- | --- | --- | --- |
| | | | | |
| | | | | |

---

## Capture checklist

- [ ] This sheet, hand-written, unedited
- [ ] App log copied — path: ______________________ time range: ____________
- [ ] `calibration/cameras.json` at commit ____________ ; Companion export hash ____________
- [ ] Task 2 stopwatch photo — time taken: ____________
- [ ] Photos of the booth screen at each failure — how many: ____
- [ ] 240 fps clips (tasks 3, 8c) — frame counts written above: ☐ yes ☐ none taken
- [ ] Findings note filed on issue #1 within 48 hours — link: ______________________
- [ ] Sheet kept with the booth lead; nothing with a name committed to the repository

---

## Desk reset (Thursday) and close-out

| | |
| --- | --- |
| Shots and Stream Deck presets restored | ☐ yes — which: ______________________ |
| Companion returned to its pre-pilot state | ☐ yes — hash checked ☐ n/a |
| Cameras parked at the Sunday static angles | ☐ yes |
| App quit; Cameras stationary 10 s later | ☐ yes — read-back checked at ____________ |
| Five-minute debrief recorded (what failed, the volunteer's words, the one change first) | ☐ yes |
| Sheet closed and signed | ☐ yes |

---

## Sign-off

Only after every row is P, F or N/R, every N/R has a reason, every fail has either a fix or a written
exception, and the failure drills (8a, 8b, 8c) all passed.

| | |
| --- | --- |
| Exceptions written (task, missed number, owner, what will be watched instead, expiry) | |
| | |
| | |
| Booth lead — printed name | |
| Booth lead — signature | |
| Date | |
| Build commit signed off | |
| Decision | ☐ fit to switch a Sunday  ☐ fit with the exceptions above  ☐ another Pilot required |
| Safety person — printed name and signature | |

Tasks 1 and 5 carry no exceptions. A signed sheet with either of them failed is not a sign-off.
