using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// Failure behaviour: one banner, chosen by an explicit precedence, and each state clears itself
/// when its port reports healthy again. The ticket's order is
/// config error &gt; switcher unknown &gt; transition &gt; camera offline &gt; preview missing.
/// </summary>
public class FailureBannerTests
{
    [Fact]
    public void A_config_error_names_the_file_and_the_bad_field_and_is_the_primary_banner()
    {
        var screen = ScreenFactory.Create(
            commands: TestConfig.OnlineCommands(),
            errors:
            [
                new ConfigError(
                    ConfigErrorCodes.SwitcherPortInvalid,
                    "switcher.port 70000 is outside 1-65535."),
            ],
            noConfig: true);

        Assert.NotNull(screen.Banner);
        Assert.Equal(FailureKind.ConfigError, screen.Banner.Kind);
        Assert.Contains(ScreenFactory.ConfigPath, screen.Banner.Detail);
        Assert.Contains("switcher.port", screen.Banner.Detail);
        Assert.Contains(ConfigErrorCodes.SwitcherPortInvalid, screen.Banner.Detail);
        Assert.False(screen.Controls.IsEnabled);
        Assert.Empty(screen.Sources);
    }

    [Fact]
    public async Task A_config_error_refuses_to_send_any_command()
    {
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            switcher: Stable(1, 3),
            commands: commands,
            errors: [new ConfigError(ConfigErrorCodes.JsonInvalid, "the file is not JSON")],
            noConfig: true);

        await screen.NudgeAsync(120, 0);
        await screen.RecallAsync("cam-3-waist");

        Assert.Empty(commands.Calls);
        Assert.Contains("config", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Switcher_unknown_outranks_camera_offline_and_preview_missing()
    {
        var switcher = new FakeSwitcher();
        switcher.Disconnected();
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(1, 2, 3));
        var previews = ScreenFactory.HealthyPreviews();
        ((FakePreviewSource)previews[TestConfig.Cam3]).State = PreviewSourceState.Unavailable;

        var screen = ScreenFactory.Create(switcher, commands, previews);

        Assert.Equal(FailureKind.SwitcherUnknown, screen.Banner!.Kind);
        Assert.Contains("state unknown", screen.Live.SourceName);
        Assert.Contains("state unknown", screen.Next.SourceName);
        Assert.False(screen.Controls.IsEnabled);
    }

    [Fact]
    public void A_transition_outranks_camera_offline()
    {
        var switcher = new FakeSwitcher();
        switcher.InTransition(live: 1, next: 3);
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(1, 2, 3));

        var screen = ScreenFactory.Create(switcher, commands, ScreenFactory.HealthyPreviews());

        Assert.Equal(FailureKind.SwitcherTransition, screen.Banner!.Kind);
    }

    [Fact]
    public void Camera_offline_outranks_preview_missing()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(1, 2, 3));
        var previews = ScreenFactory.HealthyPreviews();
        ((FakePreviewSource)previews[TestConfig.Cam3]).State = PreviewSourceState.Unavailable;

        var screen = ScreenFactory.Create(Stable(1, 3), commands, previews);

        Assert.Equal(FailureKind.CameraOffline, screen.Banner!.Kind);
        Assert.Contains("Cam-3", screen.Banner.Headline);
    }

    [Fact]
    public void Preview_missing_is_the_last_banner()
    {
        // Replace Cam-3's receiver with one that cannot see its NDI source.
        var previews = ScreenFactory.HealthyPreviews();
        ((FakePreviewSource)previews[TestConfig.Cam3]).State = PreviewSourceState.Unavailable;
        ((FakePreviewSource)previews[TestConfig.Cam3]).LastError = "NDI source not found.";
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            previews,
            previewsUnavailable: null);

        Assert.Equal(FailureKind.PreviewMissing, screen.Banner!.Kind);
        Assert.Contains("CAM3 (NDI)", screen.Banner.Headline);
    }

    [Fact]
    public void A_transition_marks_both_sources_live_and_leaves_the_guard_to_confirm()
    {
        var switcher = new FakeSwitcher();
        switcher.InTransition(live: 1, next: 3);

        var screen = ScreenFactory.Create(
            switcher,
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            previewsUnavailable: null);

        var cam1 = screen.Sources.Single(source => source.Id == TestConfig.Cam1);
        var cam3 = screen.Sources.Single(source => source.Id == TestConfig.Cam3);

        Assert.True(cam1.IsLive);
        Assert.True(cam3.IsLive);
        Assert.True(cam3.IsNext);
        Assert.True(screen.Controls.IsEnabled);
        Assert.Contains("Cam-1", screen.Banner!.Headline);
        Assert.Contains("Cam-3", screen.Banner.Headline);
        Assert.Contains("both", screen.Banner.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_offline_camera_tile_is_marked_and_its_controls_say_last_known()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(400, 500, 600));

        var screen = ScreenFactory.Create(Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.True(tile.IsOffline);
        Assert.Contains("last known", tile.PositionText, StringComparison.OrdinalIgnoreCase);
        Assert.False(screen.Controls.IsEnabled);
        Assert.Contains("Cam-3", screen.Controls.DisabledReason);
        Assert.Contains("offline", screen.Controls.DisabledReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("last known", screen.Controls.PositionText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_connecting_camera_is_named_in_its_tile_and_banner()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Connecting,
            LastPosition: null);

        var screen = ScreenFactory.Create(Stable(1, 3), commands, ScreenFactory.HealthyPreviews());

        Assert.Equal(FailureKind.CameraOffline, screen.Banner!.Kind);
        Assert.Contains("connecting", screen.Banner.Headline, StringComparison.OrdinalIgnoreCase);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).IsConnecting);
        Assert.False(screen.Controls.IsEnabled);
    }

    [Fact]
    public void A_connecting_switcher_says_so_rather_than_disconnected()
    {
        var switcher = new FakeSwitcher();
        switcher.Connecting();

        var screen = ScreenFactory.Create(switcher, TestConfig.OnlineCommands());

        Assert.Equal(FailureKind.SwitcherUnknown, screen.Banner!.Kind);
        Assert.Contains("connecting", screen.Banner.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_connected_switcher_that_has_not_sent_Live_and_Next_says_unknown()
    {
        var switcher = new FakeSwitcher();
        switcher.ConnectedUnknown();

        var screen = ScreenFactory.Create(switcher, TestConfig.OnlineCommands());

        Assert.Equal(FailureKind.SwitcherUnknown, screen.Banner!.Kind);
        Assert.Contains("unknown", screen.Banner.Headline, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("disconnected", screen.Banner.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_picture_that_stops_arriving_is_removed_rather_than_shown_stale()
    {
        var clock = new FakeClock();
        var previews = ScreenFactory.HealthyPreviews();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            previews,
            previewsUnavailable: null,
            clock: clock);

        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).Picture.HasFrame);
        Assert.Null(screen.Banner);

        clock.Advance(TimeSpan.FromSeconds(3));
        screen.Refresh();

        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam3);
        Assert.False(tile.Picture.HasFrame);
        Assert.Contains("CAM3 (NDI)", tile.Picture.PlaceholderText);
        Assert.Equal(FailureKind.PreviewMissing, screen.Banner!.Kind);
    }

    [Fact]
    public void When_the_whole_preview_module_is_unavailable_each_tile_still_names_its_ndi_source()
    {
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            previews: [],
            previewsUnavailable: "NDI runtime not found.");

        Assert.All(screen.Sources, source =>
        {
            Assert.True(source.Picture.ShowPlaceholder);
            Assert.Contains(source.NdiName, source.Picture.PlaceholderText);
            Assert.Contains("unavailable", source.Picture.PlaceholderText);
        });
    }

    [Fact]
    public void A_missing_preview_placeholder_names_the_expected_ndi_source()
    {
        var previews = ScreenFactory.HealthyPreviews();
        ((FakePreviewSource)previews[TestConfig.Cam4]).State = PreviewSourceState.Unavailable;
        ((FakePreviewSource)previews[TestConfig.Cam4]).LastError = "NDI discovery cannot see it.";

        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            previews,
            previewsUnavailable: null);

        var tile = screen.Sources.Single(source => source.Id == TestConfig.Cam4);
        Assert.False(tile.Picture.HasFrame);
        Assert.True(tile.Picture.ShowPlaceholder);
        Assert.Contains("CAM4 (NDI)", tile.Picture.PlaceholderText);
        Assert.Contains("No picture", tile.Picture.PlaceholderText);
    }

    [Fact]
    public void Recovery_clears_the_switcher_banner_without_a_manual_refresh()
    {
        var switcher = new FakeSwitcher();
        switcher.Disconnected();
        var screen = ScreenFactory.Create(
            switcher,
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            previewsUnavailable: null);
        Assert.Equal(FailureKind.SwitcherUnknown, screen.Banner!.Kind);

        switcher.Stable(1, 3);
        screen.Refresh();

        Assert.Null(screen.Banner);
    }

    [Fact]
    public void Recovery_clears_the_transition_banner()
    {
        var switcher = new FakeSwitcher();
        switcher.InTransition(live: 1, next: 3);
        var screen = ScreenFactory.Create(
            switcher,
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            previewsUnavailable: null);
        Assert.Equal(FailureKind.SwitcherTransition, screen.Banner!.Kind);

        switcher.Stable(3, 1);
        screen.Refresh();

        Assert.Null(screen.Banner);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).IsLive);
    }

    [Fact]
    public void Recovery_clears_the_camera_banner()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(1, 2, 3));
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            previewsUnavailable: null);
        Assert.Equal(FailureKind.CameraOffline, screen.Banner!.Kind);

        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Online,
            new CameraPosition(1, 2, 3));
        screen.Refresh();

        Assert.Null(screen.Banner);
        Assert.True(screen.Controls.IsEnabled);
    }

    [Fact]
    public void Recovery_clears_the_preview_banner_and_shows_the_picture()
    {
        var previews = ScreenFactory.HealthyPreviews();
        var cam3 = (FakePreviewSource)previews[TestConfig.Cam3];
        cam3.State = PreviewSourceState.Unavailable;
        cam3.LastError = "NDI source not found.";
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            TestConfig.OnlineCommands(),
            previews,
            previewsUnavailable: null);
        Assert.Equal(FailureKind.PreviewMissing, screen.Banner!.Kind);

        cam3.State = PreviewSourceState.Receiving;
        cam3.LastError = null;
        cam3.NextFrame = ScreenFactory.Frame();
        screen.Refresh();

        Assert.Null(screen.Banner);
        Assert.True(screen.Sources.Single(source => source.Id == TestConfig.Cam3).Picture.HasFrame);
    }

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }
}
