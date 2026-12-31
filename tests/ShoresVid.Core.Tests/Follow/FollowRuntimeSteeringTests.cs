using ShoresVid.Core.Cameras;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Tests.Actuation;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: the Follow runtime's 10 Hz loop. It takes the reported position through the calibration as
/// the initial pose, steps the controller, converts to the guard's Follow-steering codes and the
/// absolute zoom counts, and reaches the transport only through <see cref="CameraCommandService"/>.
/// </summary>
public class FollowRuntimeSteeringTests
{
    [Fact]
    public async Task Initial_pose_comes_from_the_reported_position_through_the_calibration()
    {
        await using var fixture = new FollowRuntimeFixture();
        var calibration = fixture.Calibration!.Find(FollowRuntimeFixture.Cam3)!;
        var setup = CameraSetup.FromCalibration(calibration);
        var expected = setup.PoseFromPosition(fixture.Cam3Transport.LastPosition!.Value);

        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.NotNull(state.Pose);
        Assert.Equal(expected.PanDegrees, state.Pose!.PanDegrees, 9);
        Assert.Equal(expected.TiltDegrees, state.Pose.TiltDegrees, 9);
        Assert.Equal(expected.ZoomPosition, state.Pose.ZoomPosition, 9);
        Assert.Equal(500 / 14.4, state.Pose.PanDegrees, 6);
        Assert.Equal(600 / 14.4, state.Pose.TiltDegrees, 6);
        Assert.Equal(700, state.Pose.ZoomPosition, 6);
    }

    [Fact]
    public async Task Unsigned_home_and_inverted_mount_convert_the_initial_pose_and_flip_the_tilt_code()
    {
        var cam3 = FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam3, inverted: true) with
        {
            Mount = new CameraMount("test mount", Inverted: true, HomePanCounts: 450, HomeTiltCounts: 150)
            {
                PositionSpace = "unsigned",
            },
            Pan = new AxisCalibration(14.4, MinCounts: 100, MaxCounts: 65000),
            Tilt = new AxisCalibration(14.4, MinCounts: 100, MaxCounts: 65000),
        };
        var calibration = new CalibrationSet(
            [
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam1),
                cam3,
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam4),
            ],
            CalibrationSource.File,
            "unsigned-inverted.json");
        await using var fixture = new FollowRuntimeFixture(calibration: calibration);
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        // Reported wire counts (500, 600, 700): (500-450)/14.4 = +3.472 deg pan,
        // inverted room tilt = -(600-150)/14.4 = -31.25 deg.
        Assert.Equal((500 - 450) / 14.4, state.Pose!.PanDegrees, 6);
        Assert.Equal(-(600 - 150) / 14.4, state.Pose.TiltDegrees, 6);
        Assert.Equal(700, state.Pose.ZoomPosition, 6);

        // A person below the eye line needs a downward room tilt; on an inverted mount the wire
        // code is positive, not negative.
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(320, TrackerTestScene.Red, top: 250, height: 100)]);
        fixture.AdvanceTick();
        fixture.AdvanceTick();

        var steers = fixture.Cam3Transport.Steers;
        Assert.Equal(2, steers.Count);
        Assert.True(steers[^1].TiltVelocity > 0,
            $"an inverted mount should send a positive wire tilt code, got {steers[^1].TiltVelocity}");
    }

    [Fact]
    public async Task Ten_hertz_steering_reaches_the_transport_as_pan_tilt_codes_and_absolute_zoom_counts()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Red)]);

        fixture.AdvanceTick(); // first tick: dt = 0, controller at rest
        fixture.AdvanceTick(); // second tick: rates ramp
        fixture.AdvanceTick(); // third tick: still 10 Hz

        var steers = fixture.Cam3Transport.Steers;
        Assert.Equal(3, steers.Count);
        Assert.Equal(new FollowSteerCall(0, 0, 700), steers[0]);
        Assert.True(steers[1].PanVelocity > 0, "a person right of the dead zone pans right");
        Assert.Equal(0, steers[1].TiltVelocity);
        Assert.InRange(steers[1].ZoomCounts, 701, 16384);
        Assert.InRange(steers[2].ZoomCounts, 1, 16384);

        // Steering goes through Follow steering, never the manual move or zoom operations.
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, state.State);
        Assert.True(state.Pose!.PanDegrees > 500 / 14.4);
    }

    [Fact]
    public async Task The_dead_zone_emits_the_explicit_stop_not_motion()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        var initialPose = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).Pose!;
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.ObserveStandingAtWaist(340, 0.34 * PreviewGeometry.DefaultHeight)]);

        fixture.AdvanceTick();
        fixture.AdvanceTick();
        fixture.AdvanceTick();

        Assert.NotEmpty(fixture.Cam3Transport.Steers);
        Assert.All(fixture.Cam3Transport.Steers, steer =>
        {
            Assert.Equal(0, steer.PanVelocity);
            Assert.Equal(0, steer.TiltVelocity);
            Assert.Equal(700, steer.ZoomCounts);
        });
        var afterPose = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).Pose!;
        Assert.Equal(initialPose.PanDegrees, afterPose.PanDegrees, 9);
        Assert.Equal(initialPose.TiltDegrees, afterPose.TiltDegrees, 9);
        Assert.Equal(initialPose.ZoomPosition, afterPose.ZoomPosition, 9);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
    }

    [Fact]
    public async Task Travel_refusal_keeps_Follow_running_and_logs_the_refused_tick()
    {
        await using var fixture = new FollowRuntimeFixture();
        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);
        fixture.Cam3Transport.LastPosition = new CameraPosition(2000, 600, 700);
        fixture.Perception.SetObservations(
            FollowRuntimeFixture.Cam3,
            [fixture.Observe(520, TrackerTestScene.Red)]);

        fixture.AdvanceTick();
        fixture.AdvanceTick();
        fixture.AdvanceTick();

        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Empty(fixture.Perception.Stopped);
        Assert.Equal(0, fixture.Cam3Transport.StopCalls);
        Assert.Single(fixture.Cam3Transport.Steers);
        Assert.Equal(0, fixture.Cam3Transport.Steers[0].PanVelocity);

        var refused = fixture.Log.Entries.Last(item => item.EventName == "follow.steering.refused");
        Assert.Equal(FollowRuntimeFixture.Cam3, refused.Fields!["camera"]);
        Assert.Equal("Following", refused.Fields["state"]);
        Assert.Equal("Refused", refused.Fields["outcome"]);
        Assert.Contains("end stop", (string)refused.Fields["reason"]!, StringComparison.Ordinal);
    }
}
