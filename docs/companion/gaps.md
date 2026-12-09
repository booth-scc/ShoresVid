# Gaps — what Companion cannot guard

This is the part of the wrong-camera problem that stays in the app. The per-button lock
in `camera-lock.md` is real, but it is a property of 130 hand-edited buttons, not of the
camera. Anything that does not go through one of those buttons is outside it.

## Table of coverage after the change

| Path | Guarded? | Why |
| --- | --- | --- |
| Press a Tier 1 button on the Stream Deck | Yes | `logic_if` in the button's down action |
| Press the same button in Companion's web/tablet UI | Yes | same action list |
| Press it through `POST /api/location/<page>/<row>/<col>/press` | Yes | same action list |
| Trigger that calls a `birddog-ptz` action directly | **No** | no button, no gate |
| `Connect Refresh` (Home r3c0) | **No** | disables/re-enables the camera connections |
| `Reboot Companio` (Home r3c1) | **No** | restarts Companion |
| Save Preset (Tier 2, if applied) | Yes | same gate; not applied by default |
| Speed buttons (Tier 3) | **No** | they do not move the camera |
| Another controller on the camera (BirdDog web UI, VISCA, NDI, ShoresVid) | **No** | invisible to Companion |
| A future camera button added without the gate | **No** | the lock is per button |

## G1 — a move already in flight

The gate is evaluated when the key goes down. It cannot retract a command. A held
pan/tilt/zoom continues to move the camera after the camera goes to Live, until the
operator releases the key (the unguarded `up` `stop` fires) or the camera reaches its
limit. On a slow pan this can be several seconds of a moving air picture.

The app must treat "camera became Live while a manual move is in progress" as an event:
stop the move, hold, and say so. The glossary's Follow exception still applies — a Follow
that was deliberately started carries on when its camera goes Live; it is the
operator-commanded moves that must stop.

## G2 — a dead, stale or restarted ATEM

`program_tally` comes from ATEM tally messages. When the ATEM is disconnected the input
has no tally, so the bare feedback is false and the lock would fail **open**. The second
condition (`Atem` status = OK) makes the Tier 1 buttons fail **closed** — but only if
Companion notices the disconnection. If the module process dies while the core still
believes the connection is "good", the guard can be stale and open. There is no
heartbeat on the tally itself in this design.

The app must fail closed on any unknown switcher state, with a visible "switcher state
unknown" indicator, and must not accept a cached tally as truth.

## G3 — the press race

Tally arrives over the network and the feedback is re-evaluated asynchronously. A press in
the window between the cut and the feedback update can slip through. The window is small
(tens of milliseconds), but a person can hit it by pressing while the cut happens.

The app can close this only by serialising the two: it owns the camera command, so it can
check the switcher's current state at the moment of the command, and it can also subscribe
to the cut itself.

## G4 — triggers and other action paths

Companion triggers can run `birddog-ptz` actions without a button. There are no triggers
in the current config (`trigger_collections` is empty and the export's `triggers` value is
`{}`), so nothing is being bypassed today. But a trigger added later — a "panic wide", a
service-start macro — would bypass the per-button gate completely.

The app must not expose a camera actuation path that skips the guard, and Companion's
camera connections should eventually be disabled (ADR 0001) so this class of path
disappears.

## G5 — the two Home buttons that can strand the system

- `Connect Refresh` (Home r3c0) disables all four camera connections **and** the Atem
  connection, waits one second, then re-enables them. During that second there is no
  camera control and no tally. With the fail-closed condition, every guarded button
  shows `NO TALLY / LOCKED` until the Atem reconnects.
- `Reboot Companio` (Home r3c1) restarts Companion. While it restarts the deck is dead;
  after it starts, the lock is only as good as the Atem connection at that moment.

Neither is guarded. Both are on the Home page, one press away.

## G6 — Save Preset and speed

Saving a preset does not move the air picture but can destroy a shot. It is Tier 2 and
optional in the change sheet. Speed buttons change the next move; they are left unguarded
so they do not compete visually with the on-air signal. If the operator changes pan speed
while a camera is Live, the *next* move (if it happens after the camera leaves Live) is
faster or slower than expected.

## G7 — another controller on the camera

Companion knows what it sent; it does not know what the camera did. The BirdDog web UI,
VISCA over IP, NDI Studio Monitor's PTZ controls, ShoresVid itself, or a second Companion
can move the camera with no tally check at all. ADR 0001 exists because two controllers
on one lens is already a failure mode; this ticket does not remove that.

## G8 — what "Live" means to the ATEM module

`program_tally` is the program tally of an input on M/E 1. It does not mean:

- the input is on **preview** (Next) — correctly not locked;
- the input is in a **USK/DSK** or a picture-in-picture — the background input's tally is
  what counts;
- the input is on an **aux** output or the **multiview**;
- the **stream** is showing it, if the stream is fed from an aux or a different output.

The ATEM 1 M/E Constellation HD has one M/E, so M/E 1 program is the natural definition
of Live. Confirm that the stream and the room screens are fed from program (or from an
aux that follows program). If the stream is fed from an aux that an operator can change
independently, Companion's lock can be right about program and wrong about the stream.
The app must take Live from the same place the stream takes it.

## G9 — the camera-to-input mapping

The config does not record which ATEM input each camera is on. The lock is only correct if
Cam-1/2S/3/4 map to the inputs chosen in the feedback. A swapped mapping silently guards
the wrong camera: the red banner appears on the wrong page and the real on-air camera's
buttons stay live. This must be confirmed at the switcher and written down.

## G10 — camera pages are not the only way to put a camera on air

The program buttons on the Home page and on every Control page put an input on air with
one press, with no confirmation. That is the switcher, not a camera move, and is out of
scope — but it means the operator can put a camera on air and then be one press away from
moving it.

## G11 — the lock is maintenance, not architecture

Every new camera button, every duplicated page, every imported page from another config
arrives unguarded. The gate lives in each button's JSON
(`definitionId: "logic_if"` with `children.condition`/`children.actions`). There is no
global "camera moves are locked" switch in Companion 4.2.2. A future audit must re-run
the inventory, not assume the lock is a property of the connection.

## What the app's Actuation guard has to cover

Mapped from the language in `GLOSSARY.md` and the decisions:

1. **One owner.** ShoresVid is the only writer to a camera; Companion's `birddog-ptz`
   connections are disabled. Then every path above that is "Companion sends a camera
   command" disappears. Until that day, this ticket's lock is the stopgap.
2. **Next only.** Operator camera controls act on the Camera on Next. Moving the Camera
   on Live requires an explicit second confirmation that names the camera and says what
   will happen ("Move Cam-1, which is ON AIR").
3. **Live is the switcher's Live**, not a selection in the UI, and it is the same Live the
   stream uses (G8). If the switcher state is unknown, fail closed (G2).
4. **Stop on transition.** If a manual move is in progress when its camera goes Live,
   stop it and hold; report it. Follow is the exception: a Follow started deliberately
   carries on when its camera goes Live, and runs only while its camera is Next or Live.
5. **Preset recall is an actuation.** Guard `recallPset` exactly like a move, including
   the second confirmation for a Live camera. A preset jump is the most visible mistake.
6. **Every path.** The guard belongs to the camera transport/service, not to one screen.
   The operator screen, the local API, the Stream Deck bridge and any future trigger must
   all go through it.
7. **No silent refusal.** A refused move must be visible: which camera, why (on air /
   state unknown), and what the operator can do instead.
8. **Log it.** Every refusal and every Live-move confirmation is an event the next
   session can read.
9. **Do not rely on the camera's own limits.** The camera will happily obey; the guard is
   the only thing between the volunteer and the air picture.
