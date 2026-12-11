using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

public class ConfirmationTests
{
    [Fact]
    public async Task Confirming_applies_exactly_the_named_command()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        var move = Assert.Single(fixture.Cam1Transport.Moves);
        Assert.Equal(1100, move.PanCounts);
        Assert.Equal(2000, move.TiltCounts);
    }

    [Fact]
    public async Task A_confirmation_token_is_single_use()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);
        var second = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(second);
        Assert.Single(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task A_confirmation_cannot_be_used_for_another_camera()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        var outcome = await fixture.Service.ConfirmAsync(request.Token, GuardFixture.Cam3, request.Command);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
        Assert.Empty(fixture.Cam3Transport.Moves);
    }

    [Fact]
    public async Task A_confirmation_cannot_be_used_for_another_command()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        var outcome = await fixture.Service.ConfirmAsync(
            request.Token,
            request.CameraId,
            CameraCommand.Zoom(80));

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
        Assert.Empty(fixture.Cam1Transport.Zooms);

        var afterwards = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);
        Assert.IsType<CommandOutcome.Refused>(afterwards);
    }

    [Fact]
    public async Task A_confirmation_expires_after_five_seconds()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Clock.Advance(TimeSpan.FromSeconds(5));
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        var refused = Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Contains("expired", refused.Message);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Cancelling_a_confirmation_is_a_no_op()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Service.Cancel(request.Token);
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Cancelling_with_an_unknown_token_is_a_no_op()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Service.Cancel("not-the-token");
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Applied>(outcome);
    }

    [Fact]
    public async Task Confirming_is_refused_when_the_switcher_became_unknown()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Switcher.Unknown();
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Confirming_is_refused_when_the_camera_went_offline()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Cam1Transport.State = CameraConnectionState.Offline;
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Confirming_is_refused_when_the_camera_left_Next_and_Live()
    {
        var fixture = new GuardFixture(live: 1, next: 3);
        var request = await NudgeOnLive(fixture);

        fixture.Switcher.Stable(live: 3, next: 2);
        var outcome = await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    private static async Task<ConfirmationRequest> NudgeOnLive(GuardFixture fixture)
    {
        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam1, panCounts: 100, tiltCounts: 0);
        return Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
    }
}
