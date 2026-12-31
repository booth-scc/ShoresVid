using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/>. These tests pin coasting through missing
/// observations, the one-second window, and the transition to Lost with no observation to steer
/// by.
/// </summary>
public class PersonTrackerCoastTests
{
    private static PersonTracker TrackWalkingPerson(out int trackId)
    {
        var tracker = new PersonTracker();
        var first = TrackerTestScene.Centred(200);
        var bound = TrackerTestScene.Update(
            tracker, [first], 0, TrackerTestScene.Frame((first.Box, TrackerTestScene.Red)));
        Assert.Equal(TrackerState.Tracking, bound.State);
        trackId = bound.TrackId!.Value;

        for (var i = 1; i <= 9; i++)
        {
            var person = TrackerTestScene.Centred(200 + 6 * i);
            var update = TrackerTestScene.Update(
                tracker, [person], i * 0.1,
                TrackerTestScene.Frame((person.Box, TrackerTestScene.Red)));
            Assert.Equal(TrackerState.Tracking, update.State);
        }

        return tracker;
    }

    [Fact]
    public void The_bound_track_coasts_with_predicted_positions_for_up_to_one_second_then_reports_Lost()
    {
        var tracker = TrackWalkingPerson(out var trackId);
        double? previousPredictedX = null;

        for (var i = 10; i <= 19; i++)
        {
            var update = TrackerTestScene.Update(tracker, [], i * 0.1);

            Assert.Equal(TrackerState.Coasting, update.State);
            Assert.NotNull(update.Observation);
            Assert.Equal(trackId, update.TrackId);
            Assert.False(update.BecameLost);
            if (previousPredictedX is { } previous)
                Assert.True(update.Observation!.CentreX > previous,
                    "a walking target should keep moving along its predicted path while coasting");
            previousPredictedX = update.Observation!.CentreX;
        }

        // Last observation was at 0.9 s; at 2.0 s the gap is 1.1 s, beyond the 1 s coast.
        var lost = TrackerTestScene.Update(tracker, [], 2.0);
        Assert.Equal(TrackerState.Lost, lost.State);
        Assert.Null(lost.Observation);
        Assert.True(lost.BecameLost);
        Assert.False(lost.Reacquired);
        Assert.False(lost.HasObservation);

        var stillLost = TrackerTestScene.Update(tracker, [], 2.1);
        Assert.Equal(TrackerState.Lost, stillLost.State);
        Assert.Null(stillLost.Observation);
        Assert.False(stillLost.BecameLost);
    }

    [Fact]
    public void Null_observations_from_a_stale_picture_are_treated_as_missing_and_reach_Lost()
    {
        var tracker = TrackWalkingPerson(out _);

        var coasting = tracker.Update(null, TrackerTestScene.DefaultFramingPoint, TimeSpan.FromSeconds(1.0));
        Assert.Equal(TrackerState.Coasting, coasting.State);
        Assert.NotNull(coasting.Observation);

        var lost = tracker.Update(null, TrackerTestScene.DefaultFramingPoint, TimeSpan.FromSeconds(2.0));
        Assert.Equal(TrackerState.Lost, lost.State);
        Assert.Null(lost.Observation);
        Assert.True(lost.BecameLost);
    }

    [Fact]
    public void Reset_clears_the_bound_identity_and_the_tracker_can_bind_again()
    {
        var tracker = TrackWalkingPerson(out _);
        tracker.Reset();

        Assert.Equal(TrackerState.Unbound, tracker.State);
        Assert.Null(tracker.BoundTrackId);

        var person = TrackerTestScene.Centred(420);
        var update = TrackerTestScene.Update(
            tracker, [person], 3.0,
            TrackerTestScene.Frame((person.Box, TrackerTestScene.Blue)));

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(420, update.Observation!.CentreX, 6);
    }
}
