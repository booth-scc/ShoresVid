using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin identity while Lost: a different
/// person is never adopted, an ambiguous re-appearance stays Lost with no observation to steer
/// by, and the same identity resumes with no jump in the reported centre or eye line.
/// </summary>
public class PersonTrackerLostIdentityTests
{
    private static PersonTracker TrackerWithLostRedPerson(out int trackId)
    {
        var tracker = new PersonTracker();
        var person = TrackerTestScene.Centred(200);
        var bound = TrackerTestScene.Update(
            tracker, [person], 0, TrackerTestScene.Frame((person.Box, TrackerTestScene.Red)));
        Assert.Equal(TrackerState.Tracking, bound.State);
        trackId = bound.TrackId!.Value;

        var lost = TrackerTestScene.Update(tracker, [], 1.5);
        Assert.Equal(TrackerState.Lost, lost.State);
        Assert.True(lost.BecameLost);
        Assert.Null(lost.Observation);
        return tracker;
    }

    [Fact]
    public void A_different_person_entering_while_Lost_is_never_adopted()
    {
        var tracker = TrackerWithLostRedPerson(out var trackId);

        for (var i = 0; i < 10; i++)
        {
            var intruder = TrackerTestScene.Centred(205);
            var frame = TrackerTestScene.Frame((intruder.Box, TrackerTestScene.Blue));
            var update = TrackerTestScene.Update(tracker, [intruder], 1.6 + i * 0.1, frame);

            Assert.Equal(TrackerState.Lost, update.State);
            Assert.Null(update.Observation);
            Assert.False(update.Reacquired);
            Assert.False(update.HasObservation);
            Assert.Equal(trackId, update.TrackId);
        }
    }

    [Fact]
    public void The_same_identity_reappearing_after_Lost_resumes_without_a_jump_in_centre_or_eye_line()
    {
        var tracker = new PersonTracker();

        // Walk a little first so a stale velocity would extrapolate if it were kept.
        for (var i = 0; i < 3; i++)
        {
            var person = TrackerTestScene.Centred(250 + 6 * i, top: 100, height: 120, eyeY: 114);
            var update = TrackerTestScene.Update(
                tracker, [person], i * 0.1,
                TrackerTestScene.Frame((person.Box, TrackerTestScene.Red)));
            Assert.Equal(TrackerState.Tracking, update.State);
        }

        var lost = TrackerTestScene.Update(tracker, [], 1.4);
        Assert.Equal(TrackerState.Lost, lost.State);
        var trackId = lost.TrackId;

        // Reappears in a different place with a different eye line; same red torso.
        var reappeared = TrackerTestScene.Centred(480, top: 120, height: 110, eyeY: 140);
        var frame = TrackerTestScene.Frame((reappeared.Box, TrackerTestScene.Red));
        var reacquired = TrackerTestScene.Update(tracker, [reappeared], 1.5, frame);

        Assert.Equal(TrackerState.Tracking, reacquired.State);
        Assert.True(reacquired.Reacquired);
        Assert.False(reacquired.BecameLost);
        Assert.False(reacquired.IdentitySwitched);
        Assert.Equal(trackId, reacquired.TrackId);
        Assert.NotNull(reacquired.Observation);
        Assert.Equal(480, reacquired.Observation!.CentreX, 6);
        Assert.Equal(140, reacquired.Observation.EyeLineY, 6);
        Assert.Equal(120, reacquired.Observation.TopY, 6);
        Assert.Equal(230, reacquired.Observation.BottomY, 6);

        // The next update continues from the new observation, not from the forgotten path.
        var next = TrackerTestScene.Centred(484, top: 120, height: 110, eyeY: 141);
        var nextUpdate = TrackerTestScene.Update(
            tracker, [next], 1.6,
            TrackerTestScene.Frame((next.Box, TrackerTestScene.Red)));
        Assert.Equal(TrackerState.Tracking, nextUpdate.State);
        Assert.False(nextUpdate.Reacquired);
        Assert.Equal(484, nextUpdate.Observation!.CentreX, 6);
        Assert.Equal(141, nextUpdate.Observation.EyeLineY, 6);
    }

    [Fact]
    public void An_observation_carrying_its_torso_appearance_reacquires_without_frame_pixels()
    {
        var tracker = new PersonTracker();
        var person = TrackerTestScene.Centred(200);
        var frame = TrackerTestScene.Frame((person.Box, TrackerTestScene.Red));
        var appearance = SpatialHsvHistogram.Compute(
            frame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height,
            person.Box,
            TrackerOptions.Default);
        Assert.NotNull(appearance);
        var bound = tracker.Update(
            [person with { Appearance = appearance }],
            TrackerTestScene.DefaultFramingPoint,
            TimeSpan.Zero);
        Assert.Equal(TrackerState.Tracking, bound.State);

        var lost = tracker.Update([], TrackerTestScene.DefaultFramingPoint, TimeSpan.FromSeconds(1.5));
        Assert.Equal(TrackerState.Lost, lost.State);

        var reappeared = TrackerTestScene.Centred(480);
        var reappearedFrame = TrackerTestScene.Frame((reappeared.Box, TrackerTestScene.Red));
        var reappearedAppearance = SpatialHsvHistogram.Compute(
            reappearedFrame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height,
            reappeared.Box,
            TrackerOptions.Default);
        var reacquired = tracker.Update(
            [reappeared with { Appearance = reappearedAppearance }],
            TrackerTestScene.DefaultFramingPoint,
            TimeSpan.FromSeconds(1.6));

        Assert.Equal(TrackerState.Tracking, reacquired.State);
        Assert.True(reacquired.Reacquired);
        Assert.False(reacquired.IdentitySwitched);
        Assert.Equal(480, reacquired.Observation!.CentreX, 6);
    }

    [Fact]
    public void An_ambiguous_reappearance_with_two_matching_people_stays_Lost_and_emits_no_observation()
    {
        var tracker = TrackerWithLostRedPerson(out _);

        var first = TrackerTestScene.Centred(200);
        var second = TrackerTestScene.Centred(400);
        var bothRed = TrackerTestScene.Frame(
            (first.Box, TrackerTestScene.Red),
            (second.Box, TrackerTestScene.Red));

        for (var i = 0; i < 4; i++)
        {
            var update = TrackerTestScene.Update(tracker, [first, second], 1.6 + i * 0.1, bothRed);

            Assert.Equal(TrackerState.Lost, update.State);
            Assert.Null(update.Observation);
            Assert.False(update.Reacquired);
            Assert.True(update.Ambiguous);
        }
    }

    [Fact]
    public void An_ambiguous_reappearance_without_appearance_information_stays_Lost()
    {
        var tracker = TrackerWithLostRedPerson(out _);

        var person = TrackerTestScene.Centred(200);
        // No frame supplied: the tracker cannot tell whether this is the bound person.
        var noFrame = TrackerTestScene.Update(tracker, [person], 1.6);
        Assert.Equal(TrackerState.Lost, noFrame.State);
        Assert.Null(noFrame.Observation);
        Assert.True(noFrame.Ambiguous);

        // A frame whose torso is too small to describe also cannot identify the person.
        var tiny = TrackerTestScene.Person(200, 110, width: 3, height: 3);
        var tinyFrame = TrackerTestScene.Frame((tiny.Box, TrackerTestScene.Red));
        var tinyUpdate = TrackerTestScene.Update(tracker, [tiny], 1.7, tinyFrame);
        Assert.Equal(TrackerState.Lost, tinyUpdate.State);
        Assert.Null(tinyUpdate.Observation);
        Assert.True(tinyUpdate.Ambiguous);
    }

    [Fact]
    public void A_partial_edge_appearance_while_Lost_stays_Lost()
    {
        var tracker = TrackerWithLostRedPerson(out _);

        // Same red torso, but the box touches the top border so it is only a partial view.
        var partial = TrackerTestScene.Centred(200, top: 0);
        var frame = TrackerTestScene.Frame((partial.Box, TrackerTestScene.Red));

        var update = TrackerTestScene.Update(tracker, [partial], 1.6, frame);

        Assert.Equal(TrackerState.Lost, update.State);
        Assert.Null(update.Observation);
        Assert.False(update.Reacquired);
    }

    [Fact]
    public void Reappearance_is_unambiguous_when_only_one_of_two_people_matches_the_bound_appearance()
    {
        var tracker = TrackerWithLostRedPerson(out var trackId);

        var samePerson = TrackerTestScene.Centred(260);
        var stranger = TrackerTestScene.Centred(420);
        var frame = TrackerTestScene.Frame(
            (samePerson.Box, TrackerTestScene.Red),
            (stranger.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [stranger, samePerson], 1.6, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.True(update.Reacquired);
        Assert.False(update.Ambiguous);
        Assert.Equal(trackId, update.TrackId);
        Assert.NotNull(update.Observation);
        Assert.Equal(260, update.Observation!.CentreX, 6);
    }
}
