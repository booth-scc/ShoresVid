# Follow belongs to the camera, not to the Next slot

The reference app starts tracking on the camera on Next and lets it carry on when that camera goes Live, but its tracker never observes the switcher, so nothing says what happens when Next moves elsewhere. ShoresVid starts a Follow on the Camera on Next (or on the Camera on Live with the Actuation guard's confirmation) and then binds it to that camera: it keeps following through a Cut or Fade to it, and keeps following while the volunteer stages another camera on Next. It runs only while its camera is Next or Live, so at most two cameras follow at once and a camera left behind by a Cut stops by itself.

## Considered Options

- **Bind Follow to the Next slot.** Rejected: it would stop at the moment the volunteer puts the followed shot on Live, and the reference app's behaviour shows that is unusable.
- **Let Follow run until explicitly stopped, whatever the switcher state.** Rejected: a camera that is not on Live can keep moving while a volunteer with one pair of eyes is watching something else.
- **Bind Follow to its camera, with the Next-or-Live invariant.** Chosen.

## Consequences

- Two cameras may follow at once during a handoff: the one on Live and the one on Next.
- The Actuation guard applies to operator-commanded moves; a running Follow is standing confirmation for its own steering, not a licence for the volunteer's hand on the Live camera.
- Handoff is manual — nothing starts or Cuts by itself — and a lost Follow holds still rather than stopping.
