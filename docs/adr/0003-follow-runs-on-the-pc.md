# Follow runs on the PC, not in the camera

The BirdDog X4 Ultra has onboard AI tracking, and the church already uses it, but it over-corrects on a waist-up shot at tele and reads as jerky, so they had fallen back to static angles. The camera's controller has no dead zone, no eased start, and no lead room, and none of those can be configured into it. ShoresVid therefore turns camera tracking off and runs Follow itself: read the camera's NDI preview, detect the person, and steer pan/tilt/zoom with VISCA over IP from the framing controller ported from the reference app.

## Considered Options

- **Use BirdDog's onboard presenter tracking.** Rejected on quality: it is the thing the church is trying to get away from.
- **Use BirdDog's onboard zone tracking.** Not rejected, deferred: it is deterministic and hands-off, but produces a small set of static angles, which is the current fallback. It returns as Zone framing in v2.
- **Pre-filter or rate-limit the camera's own moves.** Rejected: its control loop is internal and cannot be intercepted.

## Consequences

- Follow is the dominant work item and the only place the port is a genuine rewrite rather than a translation: a pose model and a person-identity matcher must be chosen for Windows.
- Each Camera needs a one-time calibration of pan/tilt degrees per VISCA count and zoom angle of view, because the reference app assumes PTZOptics units.
- The follow loop is subject to NDI preview latency and must compensate for it; it suits a person walking, not running.
