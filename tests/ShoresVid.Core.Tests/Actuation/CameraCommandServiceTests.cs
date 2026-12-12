using ShoresVid.Core.Actuation;

namespace ShoresVid.Core.Tests.Actuation;

public class CameraCommandServiceTests
{
    [Fact]
    public async Task A_nudge_on_the_camera_on_Next_is_applied()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam3, panCounts: 120, tiltCounts: -40);

        var applied = Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Contains("Cam-3", applied.Message);
        var move = Assert.Single(fixture.Cam3Transport.Moves);
        Assert.Equal(620, move.PanCounts);
        Assert.Equal(560, move.TiltCounts);
    }

    [Fact]
    public async Task A_nudge_on_the_camera_on_Live_needs_confirmation_and_does_not_move()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await fixture.Service.NudgeAsync(GuardFixture.Cam1, panCounts: 120, tiltCounts: 0);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
        Assert.Equal(GuardFixture.Cam1, request.CameraId);
        Assert.Contains("CAM-1", request.Headline);
        Assert.Contains("LIVE", request.Headline);
        Assert.Contains("nudge Cam-1", request.Detail);
        Assert.Contains("Live picture", request.Detail);
        Assert.Empty(fixture.Cam1Transport.Moves);
    }

    [Fact]
    public async Task Stop_is_applied_even_when_the_switcher_state_is_unknown()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Unknown();

        var outcome = await fixture.Service.StopAsync(GuardFixture.Cam1);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        Assert.Equal(1, fixture.Cam1Transport.StopCalls);
    }
}
