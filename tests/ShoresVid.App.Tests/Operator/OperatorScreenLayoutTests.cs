using ShoresVid.App.Operator;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Switcher;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// The screen's shape, before any failure is injected: four sources, a Live and a Next monitor,
/// and controls bound to the Camera on Next. These are the claims the prototype made; this build
/// adds no staging and no cutting.
/// </summary>
public class OperatorScreenLayoutTests
{
    private static OperatorScreenViewModel Create(
        ISwitcherState? switcher = null,
        FakeCameraCommands? commands = null,
        Dictionary<string, IPreviewSource>? previews = null,
        FakeClock? clock = null)
    {
        var config = TestConfig.Create();
        return new OperatorScreenViewModel(
            @"C:\ProgramData\ShoresVid\config.json",
            config,
            [],
            switcher ?? new FakeSwitcher(),
            commands ?? TestConfig.OnlineCommands(),
            previews ?? [],
            previewsUnavailable: "NDI is not installed in this test.",
            clock: clock ?? new FakeClock());
    }

    [Fact]
    public void Four_sources_are_shown_in_config_order()
    {
        var screen = Create();

        Assert.Equal(["Cam-1", "Cam-2S Maki", "Cam-3", "Cam-4"], screen.Sources.Select(s => s.Name));
        Assert.All(screen.Sources, source => Assert.False(string.IsNullOrWhiteSpace(source.MountText)));
    }

    [Fact]
    public void Live_and_Next_say_state_unknown_when_the_switcher_is_disconnected()
    {
        var screen = Create();

        Assert.True(screen.Live.IsUnknown);
        Assert.True(screen.Next.IsUnknown);
        Assert.Equal("state unknown — switcher not connected", screen.Live.SourceName);
        Assert.Equal("state unknown — switcher not connected", screen.Next.SourceName);
        Assert.All(screen.Sources, source => Assert.False(source.IsLive || source.IsNext));
    }

    [Fact]
    public void Live_and_Next_name_their_sources_when_the_switcher_is_current()
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live: 1, next: 3);

        var screen = Create(switcher);

        Assert.False(screen.Live.IsUnknown);
        Assert.Equal("Cam-1", screen.Live.SourceName);
        Assert.Equal("Cam-3", screen.Next.SourceName);
        Assert.True(screen.Sources.Single(s => s.Id == TestConfig.Cam1).IsLive);
        Assert.True(screen.Sources.Single(s => s.Id == TestConfig.Cam3).IsNext);
    }

    [Fact]
    public void The_controls_heading_names_the_camera_on_next()
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live: 1, next: 3);

        var screen = Create(switcher);

        Assert.Contains("Cam-3", screen.Controls.Heading);
        Assert.Equal("NEXT", screen.Controls.RoleText);
        Assert.True(screen.Controls.IsEnabled);
        Assert.Equal("", screen.Controls.DisabledReason);
    }

    [Fact]
    public void Every_control_label_names_a_signed_raw_count_and_never_a_direction()
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live: 1, next: 3);
        var screen = Create(switcher);

        var labels = new[]
        {
            screen.Controls.PanNegativeLabel,
            screen.Controls.PanPositiveLabel,
            screen.Controls.TiltPositiveLabel,
            screen.Controls.TiltNegativeLabel,
            screen.Controls.ZoomPositiveLabel,
            screen.Controls.ZoomNegativeLabel,
        };

        Assert.All(labels, label => Assert.Contains(" counts", label));
        Assert.DoesNotContain(labels, label =>
            label.Contains("left", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("right", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("up", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("down", StringComparison.OrdinalIgnoreCase) ||
            label.Contains(" in", StringComparison.OrdinalIgnoreCase) ||
            label.Contains(" out", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_maki_is_a_fixed_source_with_no_controls_and_no_shots()
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live: 1, next: 2);

        var screen = Create(switcher);

        Assert.True(screen.Controls.IsFixedSource);
        Assert.False(screen.Controls.IsEnabled);
        Assert.Empty(screen.Controls.Shots);
        Assert.Contains("fixed", screen.Controls.FixedSourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cam-2S Maki", screen.Controls.Heading);
        var maki = screen.Sources.Single(s => s.Id == TestConfig.Maki);
        Assert.True(maki.IsFixed);
        Assert.True(maki.IsControlled);
        Assert.DoesNotContain("MOVE THIS CAMERA", maki.ControlMarker);
        Assert.Contains("NO CONTROLS", maki.ControlMarker);
        Assert.Contains("FIXED PICTURE", maki.ControlMarker);
    }

    [Fact]
    public void A_ptz_camera_offers_the_shots_saved_for_that_camera()
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live: 1, next: 3);

        var screen = Create(switcher);

        Assert.Equal(["Waist – centre", "Sermon close"], screen.Controls.Shots.Select(s => s.Name));
        Assert.True(screen.Controls.Shots[0].IsSaved);
        Assert.False(screen.Controls.Shots[1].IsSaved);
        Assert.Contains("not saved", screen.Controls.Shots[1].Label, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Controls_are_disabled_with_the_switcher_reason_when_it_is_not_connected()
    {
        var screen = Create();

        Assert.False(screen.Controls.IsEnabled);
        Assert.Contains("switcher", screen.Controls.DisabledReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unknown", screen.Controls.DisabledReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void There_is_no_staging_or_cut_on_the_screen()
    {
        // Companion keeps the switcher (ADR 0001). The production model exposes commands for the
        // Camera on Next and no way to stage or cut, so a tile click cannot change Next.
        var publicMethods = typeof(OperatorScreenViewModel).GetMethods()
            .Where(method => method.DeclaringType == typeof(OperatorScreenViewModel))
            .Select(method => method.Name)
            .ToArray();

        Assert.DoesNotContain(publicMethods, name =>
            name.Contains("Stage", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Cut", StringComparison.OrdinalIgnoreCase));
    }
}
