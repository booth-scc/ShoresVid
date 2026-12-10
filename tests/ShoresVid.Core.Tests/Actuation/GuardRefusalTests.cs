using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

public class GuardRefusalTests
{
    [Fact]
    public async Task An_unknown_switcher_refuses_a_nudge_and_sends_nothing()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Unknown();

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("Cam-1", refused.Message);
        Assert.Contains("switcher state is unknown", refused.Message);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task An_offline_camera_refuses_a_nudge_on_Next_and_sends_nothing()
    {
        var fixture = new GuardFixture(live: 1, next: 3, state: CameraConnectionState.Offline);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("Cam-3", refused.Message);
        Assert.Contains("offline", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_connecting_camera_is_refused_rather_than_assumed_usable()
    {
        var fixture = new GuardFixture(live: 1, next: 3, state: CameraConnectionState.Connecting);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("still connecting", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task An_unknown_camera_id_is_refused_by_name()
    {
        var fixture = new GuardFixture();

        var outcome = await fixture.Service.NudgeAsync("cam-99", 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("cam-99", refused.Message);
        Assert.Contains("no camera", refused.Message);
    }

    [Fact]
    public async Task A_camera_neither_on_Next_nor_on_Live_is_refused()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("Cam-3", refused.Message);
        Assert.Contains("neither on Next nor on Live", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_fixed_source_cannot_be_nudged()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Maki, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("Maki", refused.Message);
        Assert.Contains("fixed source", refused.Message);
    }

    [Fact]
    public async Task Both_sides_of_a_transition_need_confirmation()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.InTransition(live: 1, next: 3);

        var outgoing = await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);
        var incoming = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 0);

        var outgoingRequest = Assert.IsType<CommandOutcome.NeedsConfirmation>(outgoing).Request;
        var incomingRequest = Assert.IsType<CommandOutcome.NeedsConfirmation>(incoming).Request;
        Assert.Contains("IS ON LIVE", outgoingRequest.Headline);
        Assert.Contains("IS GOING ON LIVE", incomingRequest.Headline);
        Assert.Contains("transition", incomingRequest.Detail);
        Assert.Empty(fixture.Cam1Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_camera_off_air_during_a_transition_is_refused()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.InTransition(live: 1, next: 2);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 0);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("neither on Next nor on Live", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_relative_move_without_a_reported_position_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        fixture.Cam3Transport.LastPosition = null;

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 10);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("has not reported its position", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_nudge_outside_the_position_range_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        fixture.Cam3Transport.LastPosition = new CameraPosition(5, 5, 5);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, -10, 0);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("outside the position range", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task An_unknown_shot_is_refused_before_anything_is_sent()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam3, "missing");

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("missing", refused.Message);
        Assert.Contains("no shot", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
    }

    [Fact]
    public async Task An_unsaved_shot_is_refused_before_anything_is_sent()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam3, "unsaved-cam-3");

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("not been saved", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
    }

    [Fact]
    public async Task A_shot_belonging_to_another_camera_is_refused()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam3, "wide-cam-1");

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("belongs to Cam-1", refused.Message);
        Assert.Empty(fixture.Cam3Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Zooms);
    }

    [Fact]
    public async Task A_shot_recall_on_Next_applies_pan_tilt_and_zoom()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam3, "wide-cam-3");

        Assert.IsType<CommandOutcome.Applied>(outcome);
        var move = Assert.Single(fixture.Cam3Transport.Moves);
        Assert.Equal(400, move.PanCounts);
        Assert.Equal(500, move.TiltCounts);
        Assert.Equal([600], fixture.Cam3Transport.Zooms);
    }

    [Fact]
    public async Task A_shot_recall_on_Live_needs_confirmation_and_applies_the_shot()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.RecallAsync(GuardFixture.Cam1, "close-cam-1");

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
        Assert.Contains("Close – lectern", request.Detail);
        Assert.Empty(fixture.Cam1Transport.Moves);

        var applied = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Applied>(applied);
        var move = Assert.Single(fixture.Cam1Transport.Moves);
        Assert.Equal(1100, move.PanCounts);
        Assert.Equal(2100, move.TiltCounts);
        Assert.Equal([4000], fixture.Cam1Transport.Zooms);
    }

    [Fact]
    public async Task Stop_passes_through_while_the_camera_is_offline()
    {
        var fixture = new GuardFixture(live: 1, next: 3, state: CameraConnectionState.Offline);

        var outcome = await fixture.Service.StopAsync(GuardFixture.Cam1);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Equal(1, fixture.Cam1Transport.StopCalls);
    }

    [Fact]
    public async Task Stop_of_an_unknown_camera_is_refused()
    {
        var fixture = new GuardFixture();

        var outcome = await fixture.Service.StopAsync("cam-99");

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("cam-99", refused.Message);
        Assert.Equal(0, fixture.Cam1Transport.StopCalls);
    }

    [Fact]
    public async Task A_wrong_camera_token_does_not_disturb_the_waiting_confirmation_for_a_different_token()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        var wrongToken = await fixture.Service.ConfirmAsync("not-the-token", request.CameraId, request.Command);
        var correctToken = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(wrongToken);
        Assert.IsType<CommandOutcome.Applied>(correctToken);
        Assert.Single(fixture.Cam1Transport.Moves);
    }

    private static async Task<ConfirmationRequest> NudgeOnLive(GuardFixture fixture)
    {
        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam1, panCounts: 100, tiltCounts: 0);
        return Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
    }
}
