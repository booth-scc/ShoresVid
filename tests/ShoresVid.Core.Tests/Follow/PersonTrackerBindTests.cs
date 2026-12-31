using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="PersonTracker.Update"/> over deterministic <see cref="PersonObservation"/>
/// sequences. These tests pin how Follow starts: the person nearest the framing point among
/// confident, complete detections, never an edge or low-confidence detection while a complete
/// person is available.
/// </summary>
public class PersonTrackerBindTests
{
    [Fact]
    public void Starting_tracking_binds_the_nearest_confident_complete_person_to_the_framing_point()
    {
        var tracker = new PersonTracker();
        var near = TrackerTestScene.Centred(330);
        var far = TrackerTestScene.Centred(520);
        var frame = TrackerTestScene.Frame(
            (near.Box, TrackerTestScene.Red),
            (far.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [far, near], 0, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(330, update.Observation!.CentreX, 6);
        Assert.Equal(near.EyeLineY, update.Observation.EyeLineY, 6);
        Assert.NotNull(update.TrackId);
        Assert.True(update.Observation.Confidence > 0);
        Assert.False(update.Reacquired);
        Assert.False(update.BecameLost);
    }

    [Fact]
    public void An_edge_detection_is_not_chosen_while_a_complete_person_is_available_even_if_closer()
    {
        var tracker = new PersonTracker();

        // The edge person is much closer to the framing point (320, 122.4) than the complete
        // person, but the box touches the top of the frame, so it is partial at the edge.
        var edge = TrackerTestScene.Centred(320, top: 0);
        var complete = TrackerTestScene.Centred(600);
        var frame = TrackerTestScene.Frame(
            (edge.Box, TrackerTestScene.Red),
            (complete.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [edge, complete], 0, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(600, update.Observation!.CentreX, 6);
    }

    [Fact]
    public void A_low_confidence_detection_is_not_bound_while_a_confident_complete_person_is_available()
    {
        var tracker = new PersonTracker();
        var low = TrackerTestScene.Centred(322, confidence: 0.2);
        var confident = TrackerTestScene.Centred(520, confidence: 0.9);
        var frame = TrackerTestScene.Frame(
            (low.Box, TrackerTestScene.Red),
            (confident.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [low, confident], 0, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(520, update.Observation!.CentreX, 6);
    }

    [Fact]
    public void No_bind_occurs_when_only_edge_detections_are_present()
    {
        var tracker = new PersonTracker();
        var edgeTop = TrackerTestScene.Centred(320, top: 0);
        var edgeBottom = TrackerTestScene.Centred(320, top: 260);
        var frame = TrackerTestScene.Frame(
            (edgeTop.Box, TrackerTestScene.Red),
            (edgeBottom.Box, TrackerTestScene.Blue));

        var update = TrackerTestScene.Update(tracker, [edgeTop, edgeBottom], 0, frame);

        Assert.Equal(TrackerState.Unbound, update.State);
        Assert.Null(update.Observation);
        Assert.Null(update.TrackId);
    }

    [Fact]
    public void No_bind_occurs_on_an_empty_frame()
    {
        var tracker = new PersonTracker();

        var update = TrackerTestScene.Update(tracker, [], 0, TrackerTestScene.Frame());

        Assert.Equal(TrackerState.Unbound, update.State);
        Assert.Null(update.Observation);
        Assert.Null(update.TrackId);
    }

    [Fact]
    public void The_caller_supplies_the_framing_point_used_for_the_nearest_person()
    {
        var leftTracker = new PersonTracker();
        var rightTracker = new PersonTracker();
        var left = TrackerTestScene.Centred(200);
        var right = TrackerTestScene.Centred(500);
        var frame = TrackerTestScene.Frame(
            (left.Box, TrackerTestScene.Red),
            (right.Box, TrackerTestScene.Blue));

        var leftBound = leftTracker.Update(
            [left, right],
            new FramingPoint(500, 120),
            TimeSpan.Zero,
            frame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height);
        var rightBound = rightTracker.Update(
            [left, right],
            new FramingPoint(200, 120),
            TimeSpan.Zero,
            frame,
            TrackerTestScene.Stride,
            TrackerTestScene.Width,
            TrackerTestScene.Height);

        Assert.Equal(500, leftBound.Observation!.CentreX, 6);
        Assert.Equal(200, rightBound.Observation!.CentreX, 6);
    }

    [Fact]
    public void An_eye_line_keypoint_is_carried_into_the_bound_observation()
    {
        var tracker = new PersonTracker();
        var person = TrackerTestScene.Centred(320, top: 100, height: 120, eyeY: 114);
        var frame = TrackerTestScene.Frame((person.Box, TrackerTestScene.Red));

        var update = TrackerTestScene.Update(tracker, [person], 0, frame);

        Assert.Equal(TrackerState.Tracking, update.State);
        Assert.NotNull(update.Observation);
        Assert.Equal(114, update.Observation!.EyeLineY, 6);
        Assert.Equal(100, update.Observation.TopY, 6);
        Assert.Equal(220, update.Observation.BottomY, 6);
    }
}
