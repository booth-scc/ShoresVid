using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin ambiguous crossings: the 3x4
/// spatial HSV torso histogram breaks a motion tie only when boxes are within about 1.5 box
/// heights, identical-looking people keep identity by inertia, and a switch needs two
/// consecutive confident observations.
/// </summary>
public class PersonTrackerCrossingTests
{
    [Fact]
    public void An_ambiguous_crossing_uses_the_spatial_HSV_torso_histogram_tie_breaker()
    {
        var tracker = new PersonTracker();
        var boundPerson = TrackerTestScene.Centred(300);
        var bound = TrackerTestScene.Update(
            tracker, [boundPerson], 0,
            TrackerTestScene.Frame((boundPerson.Box, TrackerTestScene.Red)));
        Assert.Equal(TrackerState.Tracking, bound.State);

        // Two boxes within 1.5 box heights (60 px apart, boxes 100 px tall) without overlapping
        // torsos. The blue stranger at 280 is closer to the predicted bound position (300), so
        // motion alone would pick it; the red torso at 340 is the bound person and the histogram
        // must break the tie.
        var red = TrackerTestScene.Centred(340);
        var blue = TrackerTestScene.Centred(280);
        var frame = TrackerTestScene.Frame(
            (red.Box, TrackerTestScene.Red),
            (blue.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [blue, red], 0.5, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(340, update.Observation!.CentreX, 6);
        Assert.False(update.IdentitySwitched);
    }

    [Fact]
    public void Two_identical_looking_people_keep_identity_by_inertia_rather_than_swapping()
    {
        var tracker = new PersonTracker();
        var a0 = TrackerTestScene.Centred(180);
        var b0 = TrackerTestScene.Centred(460);
        var firstFrame = TrackerTestScene.Frame(
            (a0.Box, TrackerTestScene.Red),
            (b0.Box, TrackerTestScene.Red));
        var bound = TrackerTestScene.Update(tracker, [a0, b0], 0, firstFrame);
        Assert.Equal(TrackerState.Tracking, bound.State);
        Assert.Equal(180, bound.Observation!.CentreX, 6);
        var trackId = bound.TrackId;

        for (var i = 1; i <= 40; i++)
        {
            var a = TrackerTestScene.Centred(180 + 6 * i);
            var b = TrackerTestScene.Centred(460 - 7 * i);
            var frame = TrackerTestScene.Frame(
                (a.Box, TrackerTestScene.Red),
                (b.Box, TrackerTestScene.Red));
            var update = TrackerTestScene.Update(tracker, [b, a], i * 0.1, frame);

            Assert.Equal(TrackerState.Tracking, update.State);
            Assert.Equal(trackId, update.TrackId);
            Assert.False(update.IdentitySwitched);
            Assert.NotNull(update.Observation);
            Assert.Equal(180 + 6 * i, update.Observation!.CentreX, 6);
        }
    }

    [Fact]
    public void A_single_ambiguous_observation_does_not_switch_identity_and_two_consecutive_observations_do()
    {
        var tracker = new PersonTracker();
        var boundPerson = TrackerTestScene.Centred(300);
        var bound = TrackerTestScene.Update(
            tracker, [boundPerson], 0,
            TrackerTestScene.Frame((boundPerson.Box, TrackerTestScene.Red)));
        var trackId = bound.TrackId;

        // One confident observation of a different-looking person where the bound person was.
        var stranger = TrackerTestScene.Centred(305);
        var strangerFrame = TrackerTestScene.Frame((stranger.Box, TrackerTestScene.Blue));
        var afterOne = TrackerTestScene.Update(tracker, [stranger], 0.4, strangerFrame);

        Assert.Equal(TrackerState.Coasting, afterOne.State);
        Assert.False(afterOne.IdentitySwitched);
        Assert.NotNull(afterOne.Observation);
        Assert.InRange(afterOne.Observation!.CentreX, 295, 305);
        Assert.Equal(trackId, afterOne.TrackId);

        // A second consecutive confident observation of the same stranger commits the switch.
        var strangerNext = TrackerTestScene.Centred(306);
        var nextFrame = TrackerTestScene.Frame((strangerNext.Box, TrackerTestScene.Blue));
        var afterTwo = TrackerTestScene.Update(tracker, [strangerNext], 0.5, nextFrame);

        Assert.Equal(TrackerState.Tracking, afterTwo.State);
        Assert.True(afterTwo.IdentitySwitched);
        Assert.NotNull(afterTwo.Observation);
        Assert.Equal(306, afterTwo.Observation!.CentreX, 6);
        Assert.Equal(trackId, afterTwo.TrackId);
    }

    [Fact]
    public void An_intervening_missing_observation_resets_the_identity_switch_confirmation()
    {
        var tracker = new PersonTracker();
        var boundPerson = TrackerTestScene.Centred(300);
        TrackerTestScene.Update(
            tracker, [boundPerson], 0,
            TrackerTestScene.Frame((boundPerson.Box, TrackerTestScene.Red)));

        var stranger = TrackerTestScene.Centred(305);
        var frame = TrackerTestScene.Frame((stranger.Box, TrackerTestScene.Blue));
        var first = TrackerTestScene.Update(tracker, [stranger], 0.4, frame);
        Assert.False(first.IdentitySwitched);

        var gap = TrackerTestScene.Update(tracker, [], 0.5);
        Assert.Equal(TrackerState.Coasting, gap.State);
        Assert.False(gap.IdentitySwitched);

        var again = TrackerTestScene.Centred(306);
        var againFrame = TrackerTestScene.Frame((again.Box, TrackerTestScene.Blue));
        var afterGap = TrackerTestScene.Update(tracker, [again], 0.6, againFrame);
        Assert.Equal(TrackerState.Coasting, afterGap.State);
        Assert.False(afterGap.IdentitySwitched);

        var next = TrackerTestScene.Centred(307);
        var nextFrame = TrackerTestScene.Frame((next.Box, TrackerTestScene.Blue));
        var confirmed = TrackerTestScene.Update(tracker, [next], 0.7, nextFrame);
        Assert.Equal(TrackerState.Tracking, confirmed.State);
        Assert.True(confirmed.IdentitySwitched);
        Assert.NotNull(confirmed.Observation);
        Assert.Equal(307, confirmed.Observation!.CentreX, 6);
    }

    [Fact]
    public void The_histogram_is_only_a_tie_breaker_when_boxes_are_within_about_1_5_box_heights()
    {
        var tracker = new PersonTracker();
        var boundPerson = TrackerTestScene.Centred(300);
        TrackerTestScene.Update(
            tracker, [boundPerson], 0,
            TrackerTestScene.Frame((boundPerson.Box, TrackerTestScene.Red)));

        // The matching red torso is 195 px away (more than 1.5 * 100 px box height), so it is not
        // a tie; motion alone picks the blue box at 305 even though its torso differs. The switch
        // is not committed on one observation, so the bound track coasts instead.
        var farRed = TrackerTestScene.Centred(500);
        var nearBlue = TrackerTestScene.Centred(305);
        var frame = TrackerTestScene.Frame(
            (farRed.Box, TrackerTestScene.Red),
            (nearBlue.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [farRed, nearBlue], 0.4, frame);

        Assert.Equal(TrackerState.Coasting, update.State);
        Assert.False(update.IdentitySwitched);
        Assert.NotNull(update.Observation);
        Assert.InRange(update.Observation!.CentreX, 295, 305);
    }
}
