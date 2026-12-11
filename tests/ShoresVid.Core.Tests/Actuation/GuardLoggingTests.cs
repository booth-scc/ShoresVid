using ShoresVid.Core.Actuation;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests.Actuation;

public class GuardLoggingTests
{
    [Fact]
    public async Task A_refusal_is_logged_with_camera_command_phase_reason_and_outcome()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Unknown();

        await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.refused");
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(GuardFixture.Cam1, entry.Fields!["camera"]);
        Assert.Contains("nudge pan=+10", (string)entry.Fields["command"]!);
        Assert.Equal("Unknown", entry.Fields["switcher-phase"]);
        Assert.Equal("Refused", entry.Fields["outcome"]);
        Assert.Contains("switcher state is unknown", (string)entry.Fields["reason"]!);
        Assert.Contains("Cam-1", entry.Message);
    }

    [Fact]
    public async Task A_confirmation_and_its_acceptance_are_logged()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        var prompt = await fixture.Service.NudgeAsync(GuardFixture.Cam1, 10, 0);
        var request = Assert.IsType<CommandOutcome.NeedsConfirmation>(prompt).Request;

        var requested = Assert.Single(
            fixture.Log.Entries,
            item => item.EventName == "actuation.confirmation.requested");
        Assert.Equal("NeedsConfirmation", requested.Fields!["outcome"]);
        Assert.Equal("Stable", requested.Fields["switcher-phase"]);
        Assert.Equal(GuardFixture.Cam1, requested.Fields["camera"]);

        await fixture.Service.ConfirmAsync(request.Token, request.CameraId, request.Command);

        var accepted = Assert.Single(
            fixture.Log.Entries,
            item => item.EventName == "actuation.confirmation.accepted");
        Assert.Equal("Confirmed", accepted.Fields!["outcome"]);
        Assert.Equal(GuardFixture.Cam1, accepted.Fields["camera"]);

        var applied = Assert.Single(
            fixture.Log.Entries,
            item => item.EventName == "actuation.applied");
        Assert.Equal("Applied", applied.Fields!["outcome"]);
        Assert.Equal("Stable", applied.Fields["switcher-phase"]);
        Assert.Equal(GuardFixture.Cam1, applied.Fields["camera"]);
    }

    [Fact]
    public async Task An_applied_Next_command_is_logged()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        await fixture.Service.NudgeAsync(GuardFixture.Cam3, 10, 0);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.applied");
        Assert.Equal(GuardFixture.Cam3, entry.Fields!["camera"]);
        Assert.Equal("Applied", entry.Fields["outcome"]);
        Assert.Contains("Cam-3", entry.Message);
    }

    [Fact]
    public async Task A_negative_nudge_is_logged_as_signed_counts_never_a_direction()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        await fixture.Service.NudgeAsync(GuardFixture.Cam3, -120, -80);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.applied");
        Assert.Equal("nudge pan=−120 tilt=−80 counts", entry.Fields!["command"]);
        Assert.Contains("pan −120 counts", entry.Message);
        Assert.Contains("tilt −80 counts", entry.Message);
        Assert.DoesNotContain("left", entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("down", entry.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_stop_is_logged_even_when_the_switcher_is_unknown()
    {
        var fixture = new GuardFixture();
        fixture.Switcher.Unknown();

        await fixture.Service.StopAsync(GuardFixture.Cam1);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.applied");
        Assert.Equal("Unknown", entry.Fields!["switcher-phase"]);
        Assert.Equal("stop", entry.Fields["command"]);
        Assert.Equal("Applied", entry.Fields["outcome"]);
    }

    [Fact]
    public async Task A_follow_steering_refusal_is_logged()
    {
        var fixture = new GuardFixture(live: 1, next: 3);

        await fixture.Service.SteerFollowAsync(GuardFixture.Cam1, 10, 0);

        var entry = Assert.Single(fixture.Log.Entries, item => item.EventName == "actuation.refused");
        Assert.Contains("not following", (string)entry.Fields!["reason"]!);
        Assert.Equal("Refused", entry.Fields["outcome"]);
    }
}
