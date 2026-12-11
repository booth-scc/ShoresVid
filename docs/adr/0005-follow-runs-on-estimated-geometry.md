# Follow runs on estimated geometry

The three X4 Ultras were measured for position space, end stops and scale on 2026-12-10: signed 16-bit, pan −2448…+2448, tilt −432…+1296, 14.4 counts/degree on both axes (the clamped span over the vendor mechanical range). That measurement leaves the zoom → horizontal-angle-of-view curve unmeasured, and it assumes linearity rather than testing it. The protractor, wall and 240 fps phone session that would settle both is not planned for v1, and Follow is the dominant build item. Waiting for it would stall the work for a one-off session.

Follow therefore runs on **estimated geometry**:

- **Pan/tilt scale:** 14.4 counts/degree, treated as linear across the measured travel.
- **Zoom → HFOV:** a curve anchored to the vendor's 60° wide and 3.5° tele endpoints, with focal length linear in zoom position:

  ```text
  r        = tan(60°/2) / tan(3.5°/2) = 18.90
  hfov(p)  = 2·atan( tan(30°) / (1 + (r − 1)·p / 0x4000) )
  ```

  and `0x0000` assumed to be the wide end. The nine-point result is stored per camera in
  `zoom.hfovEstimateDegrees` with `zoom.hfovEstimateSource`.
- **Speed:** a conservative 15 °/s cap on both axes at both zoom ends, stored in
  `speedEstimate` with its source. It is anchored to the measured full-range pan (340° in about
  20 s at speed code 10, ~17 °/s), not to a speed sweep. Follow under-commands rather than
  overshoots.
- **Mount inversion:** declared upright for all three X4s (`mount.inverted: false`).

The measured table stays in `zoom.hfovDegrees` and wins whenever it has points. `status` stays `partial`: the file records that the geometry is estimated, not calibrated. The operator screen must say "estimated" wherever it would otherwise imply a measurement.

Command-to-motion stays null. Follow runs closed-loop on the preview at its own rate and may use a conservative 250 ms delay (research #3) when predicting; the position-poll lower bounds in `latencyMs` are **not** that figure and must not be added as if they were.

## Considered Options

- **Block Follow on the protractor/tape/phone session.** Rejected: it stalls the dominant work item for a measurement that is not happening now, and a measured table can replace the estimate later without a code change.
- **Use the reference app's PTZOptics constants.** Rejected: its 14.4 counts/degree coincides with the measured X4 scale, but its 58° wide angle and linear pixel factor are not this camera. Use the X4 endpoints and the full `atan` pixel conversion.
- **Use BirdDog's onboard tracking.** Rejected in ADR 0003.
- **Vendor endpoints plus the measured scale, with the curve labelled as an estimate.** Chosen.

## Consequences

- Follow can run on all three X4s now. The pilot judges whether the mid-zoom framing is good enough; if it is not, the measured table is the fix and no app change is needed.
- Mid-zoom HFOV is the weak point: the curve assumes focal length is linear in zoom position, and the vendor endpoints imply an 18.9× ratio while the model is sold as 20×. A waist-up shot at tele is where an error will show first.
- The 15 °/s speed cap is a ceiling, not the camera's curve: Follow may feel sluggish, and the code-to-rate mapping at other speed codes is still unmeasured. If the pilot finds it too slow, the next step is the speed sweep, not a higher guess.
- The cameras were shut down before the speed sweep could run. Everything here is therefore reproducible without the rig; the measurement session remains the way to replace the estimate with a table.
- A swapped X4 inherits the model scale and curve but must have its home/end stops re-measured; an inverted camera must have `mount.inverted` corrected.
- The map's "Follow trusted at tele" becomes "Follow runs on estimated geometry, judged at the pilot", with the measurement as the follow-up if it is not good enough.
