using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin the constant-velocity Kalman
/// prediction and Hungarian motion association while the bound person is visible.
/// </summary>
public class PersonTrackerMotionTests
{
    [Fact]
    public void A_walking_person_is_tracked_and_keeps_the_same_identity()
    {
        var tracker = new PersonTracker();
        var first = TrackerTestScene.Centred(200);
        var firstFrame = TrackerTestScene.Frame((first.Box, TrackerTestScene.Red));
        var bound = TrackerTestScene.Update(tracker, [first], 0, firstFrame);
        Assert.Equal(TrackerState.Tracking, bound.State);
        var trackId = bound.TrackId;

        for (var i = 1; i <= 10; i++)
        {
            var person = TrackerTestScene.Centred(200 + 6 * i);
            var frame = TrackerTestScene.Frame((person.Box, TrackerTestScene.Red));
            var update = TrackerTestScene.Update(tracker, [person], i * 0.1, frame);

            Assert.Equal(TrackerState.Tracking, update.State);
            Assert.NotNull(update.Observation);
            Assert.Equal(200 + 6 * i, update.Observation!.CentreX, 6);
            Assert.Equal(trackId, update.TrackId);
            Assert.False(update.BecameLost);
            Assert.False(update.Reacquired);
        }
    }

    [Fact]
    public void Two_people_crossing_are_kept_distinct_by_the_motion_gate_alone()
    {
        var tracker = new PersonTracker();

        // Person A walks right at 6 px per 0.1 s from x=180; person B walks left at 7 px per
        // 0.1 s from x=460. They cross near the middle. No frame is supplied, so there is no
        // torso histogram: only the Kalman predictions and the Hungarian motion gate decide.
        var a0 = TrackerTestScene.Centred(180);
        var b0 = TrackerTestScene.Centred(460);
        var bound = TrackerTestScene.Update(tracker, [a0, b0], 0);
        Assert.Equal(TrackerState.Tracking, bound.State);
        Assert.Equal(180, bound.Observation!.CentreX, 6);
        var trackId = bound.TrackId;

        for (var i = 1; i <= 40; i++)
        {
            var a = TrackerTestScene.Centred(180 + 6 * i);
            var b = TrackerTestScene.Centred(460 - 7 * i);
            var update = TrackerTestScene.Update(tracker, [a, b], i * 0.1);

            Assert.Equal(TrackerState.Tracking, update.State);
            Assert.NotNull(update.Observation);
            Assert.Equal(trackId, update.TrackId);
            Assert.InRange(update.Observation!.CentreX, 180 + 6 * i - 1e-6, 180 + 6 * i + 1e-6);
        }
    }

    [Fact]
    public void Shuffling_the_observation_list_does_not_change_which_person_is_bound()
    {
        var trackerA = new PersonTracker();
        var trackerB = new PersonTracker();

        var a0 = TrackerTestScene.Centred(180);
        var b0 = TrackerTestScene.Centred(460);
        TrackerTestScene.Update(trackerA, [a0, b0], 0);
        TrackerTestScene.Update(trackerB, [b0, a0], 0);

        for (var i = 1; i <= 20; i++)
        {
            var a = TrackerTestScene.Centred(180 + 6 * i);
            var b = TrackerTestScene.Centred(460 - 7 * i);
            var ua = TrackerTestScene.Update(trackerA, [a, b], i * 0.1);
            var ub = TrackerTestScene.Update(trackerB, [b, a], i * 0.1);

            Assert.Equal(TrackerState.Tracking, ua.State);
            Assert.Equal(TrackerState.Tracking, ub.State);
            Assert.Equal(ua.Observation!.CentreX, ub.Observation!.CentreX, 6);
        }
    }
}
