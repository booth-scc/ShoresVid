using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Seam: <see cref="FollowRuntime.StartAsync"/> and <see cref="FollowRuntime.ConfirmStartAsync"/>.
/// A refused start states a plain reason, sends nothing, starts no perception worker and leaves
/// the Camera untouched. A Live start (or Next == Live) waits for the guard confirmation and
/// begins only when Confirm succeeds.
/// </summary>
public class FollowRuntimeStartTests
{
    private static void AssertNoTransportSent(FollowRuntimeFixture fixture)
    {
        foreach (var transport in new[] { fixture.Cam1Transport, fixture.Cam3Transport, fixture.Cam4Transport })
        {
            Assert.Empty(transport.Moves);
            Assert.Empty(transport.Zooms);
            Assert.Empty(transport.Steers);
            Assert.Equal(0, transport.StopCalls);
        }
    }

    private static void AssertNothingSent(FollowRuntimeFixture fixture)
    {
        Assert.Empty(fixture.Perception.Started);
        AssertNoTransportSent(fixture);
    }

    private static async Task AssertStartRefusedAsync(
        FollowRuntimeFixture fixture,
        string cameraId,
        string expectedReasonPart)
    {
        var outcome = await fixture.Runtime.StartAsync(cameraId);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains(expectedReasonPart, refused.Message, StringComparison.OrdinalIgnoreCase);
        AssertNothingSent(fixture);
        Assert.False(fixture.Service.IsFollowing(cameraId));
        Assert.Empty(fixture.Runtime.FollowingCameras);
        var state = fixture.Runtime.Snapshot(cameraId);
        Assert.Equal(FollowState.Unavailable, state.State);
        Assert.Equal(refused.Message, state.Reason);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "follow.start.refused");
        Assert.Equal(cameraId, entry.Fields!["camera"]);
        Assert.Equal("Unavailable", entry.Fields["state"]);
        Assert.Equal("Refused", entry.Fields["outcome"]);
        Assert.Equal(refused.Message, entry.Fields["reason"]);
    }

    [Fact]
    public async Task Start_refuses_when_the_switcher_is_unusable()
    {
        await using var fixture = new FollowRuntimeFixture();
        fixture.Switcher.Unknown();

        await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "switcher");
    }

    [Fact]
    public async Task Start_refuses_when_the_camera_is_offline_or_connecting_with_no_position()
    {
        await using (var fixture = new FollowRuntimeFixture())
        {
            fixture.Cam3Transport.State = CameraConnectionState.Offline;
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "offline");
        }

        await using (var fixture = new FollowRuntimeFixture())
        {
            fixture.Cam3Transport.State = CameraConnectionState.Connecting;
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "connecting");
        }

        await using (var fixture = new FollowRuntimeFixture())
        {
            fixture.Cam3Transport.LastPosition = null;
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "position");
        }
    }

    [Fact]
    public async Task Start_refuses_when_calibration_is_not_loaded_or_cannot_drive_the_camera()
    {
        var empty = new CalibrationSet([], CalibrationSource.File, "empty.json");
        await using (var fixture = new FollowRuntimeFixture(calibration: empty))
        {
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "calibration");
        }

        var incomplete = FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam3) with
        {
            Mount = new CameraMount("test mount", null, 0, 0) { PositionSpace = "signed" },
        };
        var set = new CalibrationSet(
            [
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam1),
                incomplete,
                FollowRuntimeFixture.CalibrationFor(FollowRuntimeFixture.Cam4),
            ],
            CalibrationSource.File,
            "partial.json");
        await using (var fixture = new FollowRuntimeFixture(calibration: set))
        {
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "mount.inverted");
        }
    }

    [Fact]
    public async Task Start_refuses_when_the_picture_is_missing_or_stale()
    {
        await using (var fixture = new FollowRuntimeFixture())
        {
            // No frame was published to the Camera's Preview tap.
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "Picture");
        }

        await using (var fixture = new FollowRuntimeFixture())
        {
            fixture.PublishFresh(FollowRuntimeFixture.Cam3);
            fixture.Advance(TimeSpan.FromMilliseconds(2100));
            await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, "Picture");
        }
    }

    [Theory]
    [InlineData("warm")]
    [InlineData("model-missing")]
    [InlineData("model-corrupt")]
    [InlineData("runtime")]
    [InlineData("faulted")]
    public async Task Start_refuses_with_the_named_reason_when_perception_is_not_ready(string kind)
    {
        var availability = kind switch
        {
            "warm" => PerceptionAvailability.WarmingUp(),
            "model-missing" => PerceptionAvailability.ModelMissing("yolox.onnx", "C:\\models"),
            "model-corrupt" => PerceptionAvailability.ModelCorrupt("yolox.onnx", "bad tensor"),
            "runtime" => PerceptionAvailability.RuntimeUnavailable("no DirectML"),
            _ => PerceptionAvailability.Faulted("boom"),
        };
        var expected = kind switch
        {
            "warm" => "warming",
            "model-missing" => "yolox.onnx",
            "model-corrupt" => "bad tensor",
            "runtime" => "no DirectML",
            _ => "boom",
        };

        await using var fixture = new FollowRuntimeFixture();
        fixture.Perception.Availability = availability;
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);

        await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Cam3, expected);
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.False(state.Estimated);
        Assert.Null(state.StopCause);
    }

    [Fact]
    public async Task Start_refuses_the_fixed_source_and_starts_nothing()
    {
        await using var fixture = new FollowRuntimeFixture();

        await AssertStartRefusedAsync(fixture, FollowRuntimeFixture.Maki, "fixed source");
        Assert.Equal(FollowState.Unavailable, fixture.Runtime.Snapshot(FollowRuntimeFixture.Maki).State);
    }

    [Fact]
    public async Task Start_refuses_when_the_guard_refuses_a_camera_neither_on_Next_nor_Live()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 2);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);

        var refused = Assert.IsType<CommandOutcome.Refused>(
            await fixture.Runtime.StartAsync(FollowRuntimeFixture.Cam3));

        Assert.Contains("neither on Next nor on Live", refused.Message);
        AssertNothingSent(fixture);
        Assert.Equal(FollowState.Unavailable, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
        Assert.Contains(fixture.Log.Entries, item =>
            item.EventName == "follow.start.refused" &&
            item.Fields!["outcome"] as string == "Refused");
    }

    [Fact]
    public async Task Starting_on_Next_binds_Follow_starts_perception_and_sends_no_motion()
    {
        await using var fixture = new FollowRuntimeFixture();
        Assert.Equal(4, fixture.Runtime.Snapshots.Count);
        Assert.All(fixture.Runtime.Snapshots, state => Assert.Equal(FollowState.Off, state.State));

        await fixture.StartOnNextAsync(FollowRuntimeFixture.Cam3);

        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        var state = fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3);
        Assert.Equal(FollowState.Following, state.State);
        Assert.Equal(ShotSize.Waist, state.ShotSize);
        Assert.Null(state.StopCause);
        Assert.Null(state.Reason);
        Assert.Equal(new[] { FollowRuntimeFixture.Cam3 }, fixture.Runtime.FollowingCameras);
        Assert.Equal(new[] { FollowRuntimeFixture.Cam3 }, fixture.Perception.Started);
        Assert.Same(fixture.Taps[FollowRuntimeFixture.Cam3], fixture.Perception.StartedTaps[FollowRuntimeFixture.Cam3]);
        AssertNoTransportSent(fixture);
        Assert.Contains(fixture.Log.Entries, item => item.EventName == "follow.started");
        Assert.All(
            fixture.Runtime.Snapshots.Where(state => state.CameraId != FollowRuntimeFixture.Cam3),
            state => Assert.Equal(FollowState.Off, state.State));
    }

    [Fact]
    public async Task Starting_on_Live_waits_for_the_guard_confirmation_and_begins_only_on_confirm()
    {
        await using var fixture = new FollowRuntimeFixture(live: 1, next: 3);

        fixture.PublishFresh(FollowRuntimeFixture.Cam1);
        var prompt = await fixture.Runtime.StartAsync(FollowRuntimeFixture.Cam1);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        Assert.Equal(FollowRuntimeFixture.Cam1, request.CameraId);
        Assert.Contains("CAM-1 IS ON LIVE", request.Headline);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam1));
        Assert.Empty(fixture.Perception.Started);
        AssertNothingSent(fixture);
        Assert.NotEqual(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam1).State);
        Assert.DoesNotContain(fixture.Log.Entries, item => item.EventName == "follow.started");

        // A wrong token starts nothing.
        var wrong = await fixture.Runtime.ConfirmStartAsync(
            "not-the-token",
            request.CameraId,
            request.Command);
        Assert.IsType<CommandOutcome.Refused>(wrong);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam1));
        Assert.Empty(fixture.Perception.Started);

        // A cancelled confirmation leaves the Camera untouched and starts nothing.
        fixture.Runtime.CancelStart(request.Token);
        var afterCancel = await fixture.Runtime.ConfirmStartAsync(
            request.Token,
            request.CameraId,
            request.Command);
        Assert.IsType<CommandOutcome.Refused>(afterCancel);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam1));
        Assert.Empty(fixture.Perception.Started);
        AssertNothingSent(fixture);

        // The next prompt confirmed starts Follow.
        var second = await fixture.Runtime.StartAsync(FollowRuntimeFixture.Cam1);
        var confirmedRequest = Assert.IsType<CommandOutcome.NeedsConfirmation>(second).Request;
        var applied = await fixture.Runtime.ConfirmStartAsync(
            confirmedRequest.Token,
            confirmedRequest.CameraId,
            confirmedRequest.Command);

        Assert.IsType<CommandOutcome.Applied>(applied);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam1));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam1).State);
        Assert.Equal(new[] { FollowRuntimeFixture.Cam1 }, fixture.Perception.Started);
        AssertNoTransportSent(fixture);
        Assert.Contains(fixture.Log.Entries, item => item.EventName == "follow.started");
    }

    [Fact]
    public async Task A_camera_both_on_Next_and_Live_takes_the_same_confirmation()
    {
        await using var fixture = new FollowRuntimeFixture(live: 3, next: 3);
        fixture.PublishFresh(FollowRuntimeFixture.Cam3);

        var prompt = await fixture.Runtime.StartAsync(FollowRuntimeFixture.Cam3);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;
        Assert.Contains("CAM-3 IS ON LIVE", request.Headline);
        Assert.False(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Empty(fixture.Perception.Started);

        var applied = await fixture.Runtime.ConfirmStartAsync(
            request.Token,
            request.CameraId,
            request.Command);
        Assert.IsType<CommandOutcome.Applied>(applied);
        Assert.True(fixture.Service.IsFollowing(FollowRuntimeFixture.Cam3));
        Assert.Equal(FollowState.Following, fixture.Runtime.Snapshot(FollowRuntimeFixture.Cam3).State);
    }
}
