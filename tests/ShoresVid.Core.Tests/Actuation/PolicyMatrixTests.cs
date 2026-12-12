using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;

namespace ShoresVid.Core.Tests.Actuation;

/// <summary>The switcher phase × command × camera-position matrix the ticket asks to be tested.</summary>
public class PolicyMatrixTests
{
    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task Stable_Next_applies(string command)
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await Issue(fixture, command, GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.Applied>(outcome);
        AssertTransported(fixture.Cam3Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task Stable_Live_needs_confirmation(string command)
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var outcome = await Issue(fixture, command, GuardFixture.Cam1);

        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome).Request;
        Assert.Equal(GuardFixture.Cam1, request.CameraId);
        AssertNotTransported(fixture.Cam1Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task Stable_neither_is_refused(string command)
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Stable(live: 1, next: 2);

        var outcome = await Issue(fixture, command, GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        AssertNotTransported(fixture.Cam3Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task InTransition_outgoing_Live_needs_confirmation(string command)
    {
        var fixture = new GuardFixture();
        fixture.Switcher.InTransition(live: 1, next: 3);

        var outcome = await Issue(fixture, command, GuardFixture.Cam1);

        Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome);
        AssertNotTransported(fixture.Cam1Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task InTransition_incoming_Next_needs_confirmation(string command)
    {
        var fixture = new GuardFixture();
        fixture.Switcher.InTransition(live: 1, next: 3);

        var outcome = await Issue(fixture, command, GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.NeedsConfirmation>(outcome);
        AssertNotTransported(fixture.Cam3Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task InTransition_off_air_is_refused(string command)
    {
        var fixture = new GuardFixture();
        fixture.Switcher.InTransition(live: 1, next: 2);

        var outcome = await Issue(fixture, command, GuardFixture.Cam3);

        Assert.IsType<CommandOutcome.Refused>(outcome);
        AssertNotTransported(fixture.Cam3Transport);
    }

    [Theory]
    [InlineData("nudge")]
    [InlineData("zoom")]
    [InlineData("recall")]
    public async Task Unknown_refuses_every_command_on_either_camera(string command)
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Unknown();

        Assert.IsType<CommandOutcome.Refused>(await Issue(fixture, command, GuardFixture.Cam1));
        Assert.IsType<CommandOutcome.Refused>(await Issue(fixture, command, GuardFixture.Cam3));

        AssertNotTransported(fixture.Cam1Transport);
        AssertNotTransported(fixture.Cam3Transport);
    }

    [Fact]
    public async Task Stop_is_the_one_command_that_passes_through_every_phase()
    {
        foreach (var phase in new[] { "stable", "transition", "unknown" })
        {
            var fixture = new GuardFixture(live: 1, next: 3);
            switch (phase)
            {
                case "transition":
                    fixture.Switcher.InTransition(live: 1, next: 3);
                    break;
                case "unknown":
                    fixture.Switcher.Unknown();
                    break;
            }

            var outcome = await fixture.Service.StopAsync(GuardFixture.Cam1);

            Assert.IsType<CommandOutcome.Applied>(outcome);
            Assert.Equal(1, fixture.Cam1Transport.StopCalls);
        }
    }

    private static Task<CommandOutcome> Issue(GuardFixture fixture, string command, string cameraId) =>
        command switch
        {
            "nudge" => fixture.Service.NudgeAsync(cameraId, panCounts: 10, tiltCounts: 5),
            "zoom" => fixture.Service.ZoomAsync(cameraId, zoomCounts: 25),
            "recall" => fixture.Service.RecallAsync(
                cameraId,
                cameraId == GuardFixture.Cam1 ? "close-cam-1" : "wide-cam-3"),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown test command."),
        };

    private static void AssertTransported(FakeCameraTransport transport) =>
        Assert.True(transport.Moves.Count + transport.Zooms.Count > 0, "the command never reached the transport");

    private static void AssertNotTransported(FakeCameraTransport transport)
    {
        Assert.Empty(transport.Moves);
        Assert.Empty(transport.Zooms);
    }
}
