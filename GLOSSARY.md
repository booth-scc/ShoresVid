# ShoresVid

The Windows control surface for Shores Community Church's live production: the switcher's Next and Live, the cameras' pictures, saved shots, and a camera that follows the speaker. It replaces a macOS-only reference app that assumed Canon cameras and Apple's Vision framework.

## Language

### Switcher

**Live**:
The source currently on Live — what the congregation and the stream are seeing.
_Avoid_: Program, on-air, active

**Next**:
The source the operator has staged, which the next Cut or Fade puts on Live.
_Avoid_: Preview source, standby, cue

**Program-direct key**:
A switcher key that puts its source straight on Live. It changes Live only; Next stays where it was. Not a Cut or Fade.
_Avoid_: Cut, quick cut, transition

**Cut**:
An instant change of Live to Next. A Cut **swaps** them: the incoming source is now Live and the outgoing source becomes Next.

**Fade**:
A timed change of Live to Next. When it completes, it **swaps** them exactly as a Cut does.

**Camera on Next**:
The Camera whose source is staged on Next.
_Avoid_: Selected camera, active camera

**Camera on Live**:
The Camera whose source is on Live.
_Avoid_: Program camera, active camera

### Camera

**Camera**:
One controllable BirdDog PTZ. Three X4 Ultras; the Maki Ultra is a fixed box camera and is not a Camera.
_Avoid_: PTZ, head, unit

**Shot**:
A named, saved framing of a Camera — pan, tilt and zoom, with exposure when it was saved as an exposure shot.
_Avoid_: Preset, position, pose

**Shot size**:
How much of the person a shot holds: **close** (shoulders up), **waist**, or **full** (full length).
_Avoid_: Framing, crop

### Following

**Follow**:
The app's own continuous loop: read the camera's picture, find the person, and steer the camera smoothly. One Follow runs per Camera, and only while that Camera is Next or Live. This is the behaviour ShoresVid exists to provide.
_Avoid_: Auto-follow, auto-tracking, AI tracking

**Lost**:
A Following camera whose person is not in its picture; it holds its shot and waits rather than hunting.
_Avoid_: Searching, tracking error, target lost

**Handoff**:
The volunteer moving Follow from one Camera to the next. It never happens automatically.
_Avoid_: Auto-handoff, takeover, switch

**Camera tracking**:
The BirdDog's own onboard AI tracking, running inside the camera. Smooth enough for slow moves only; over-corrects at tele on a waist shot.
_Avoid_: Follow, auto-follow

**Framing rule**:
The numeric definition of a shot size: where the eye line sits, how large the person is, how much lead room is left, and how much movement is ignored.
_Avoid_: Composition, style

**Dead zone**:
The central area of the picture in which no camera movement is commanded, so small movements do not move the shot.
_Avoid_: Threshold, tolerance

**Lead room**:
Space left in front of a person who is walking or facing, on the side they are heading.

**Estimated geometry**:
The vendor-derived zoom→HFOV curve, the declared speed cap, the assumed zoom direction and the conservative 250 ms delay used when no measurement exists. Follow may run on it, but the screen says **estimated**; a measured value replaces it without a code change. See ADR 0005.
_Avoid_: Calibration, calibrated

**Zone framing**:
A Camera holding a saved shot and easing to another when a person enters a defined area of the stage. Discrete rather than continuous. Deferred to v2.
_Avoid_: Zone tracking, region tracking

### Operator

**Volunteer**:
The person running a service from the operator screen. Assumed to be non-technical and possibly new each week.
_Avoid_: User, operator, tech

**Actuation guard**:
The rule that the volunteer's camera controls act only on the Camera on Next, and that moving the Camera on Live requires an explicit second confirmation. Follow's steering is not an operator-commanded move: a Follow that was started deliberately carries on when its Camera goes Live, and runs only while that Camera is Next or Live.
_Avoid_: Interlock, safety lock

**Safety stop**:
A stop ShoresVid sends on its own: on quit, when Next changes, when a Camera goes Live mid-move, when the control is released or its lease lapses, or when a Camera goes offline. It always carries a cause the screen can say out loud.
_Avoid_: Panic stop, kill switch, emergency stop

**Picture**:
The image a tile or monitor shows. A Camera's Picture comes from its NDI preview, not from the switcher.
_Avoid_: Feed, stream, video

**Preview**:
NDI's low-bandwidth picture, used for tiles and for Follow. Never the picture that goes to air.
_Avoid_: Proxy, thumbnail, low-res

### Change

**Pilot**:
Running ShoresVid at a Thursday rehearsal or an early Sunday service to judge it before switching a real service over.
_Avoid_: Trial, test, beta
