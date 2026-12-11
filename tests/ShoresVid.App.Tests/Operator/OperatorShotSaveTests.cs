using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// Saving a Shot is a config write from the reported position, never a camera command. The grid
/// updates in place and the guard learns the new Shot so a recall works without a restart.
/// </summary>
public class OperatorShotSaveTests
{
    [Fact]
    public async Task Saving_uses_the_reported_position_and_refreshes_the_grid_in_place()
    {
        var commands = TestConfig.OnlineCommands();
        var writer = new FakeShotWriter();
        var config = TestConfig.Create();
        var saved = new ShotConfig("cam-3-lectern", TestConfig.Cam3, "Lectern", 400, 500, 600);
        writer.Result = new ShotSaveResult(
            ShotSaveStatus.Saved,
            "Saved “Lectern” on Cam-3 at pan 400 · tilt 500 · zoom 600 counts.",
            saved,
            [.. config.Shots, saved]);

        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            config: config,
            shotWriter: writer);
        screen.Controls.NewShotName = "Lectern";

        await screen.SaveShotAsync();

        var call = Assert.Single(writer.Calls);
        Assert.Contains($"{ScreenFactory.ConfigPath}|cam-3|Lectern|100,200,300", call);
        Assert.Contains(screen.Controls.Shots, shot => shot.Id == "cam-3-lectern");
        Assert.Equal("", screen.Controls.NewShotName);
        Assert.Equal(writer.Result.Shots, Assert.Single(commands.ReloadedShots));
        Assert.Contains("Saved", screen.NoticeText);
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task A_writer_refusal_is_shown_and_the_grid_does_not_change()
    {
        var commands = TestConfig.OnlineCommands();
        var writer = new FakeShotWriter
        {
            Result = new ShotSaveResult(
                ShotSaveStatus.DuplicateName,
                "Cam-3 already has a shot called “Lectern”. Nothing was saved; choose another name.",
                null,
                TestConfig.Create().Shots),
        };

        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);
        screen.Controls.NewShotName = "Lectern";

        await screen.SaveShotAsync();

        Assert.Single(writer.Calls);
        Assert.Equal(
            ["Waist – centre", "Sermon close"],
            screen.Controls.Shots.Select(shot => shot.Name));
        Assert.Contains("already has a shot", screen.NoticeText);
        Assert.Empty(commands.ReloadedShots);
    }

    [Fact]
    public async Task A_camera_without_a_current_position_is_refused_before_the_writer()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Online,
            LastPosition: null);
        var writer = new FakeShotWriter();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);
        screen.Controls.NewShotName = "Lectern";

        await screen.SaveShotAsync();

        Assert.Empty(writer.Calls);
        Assert.Contains("not reported", screen.NoticeText);
    }

    [Fact]
    public async Task An_offline_camera_is_refused_before_the_writer()
    {
        var commands = TestConfig.OnlineCommands();
        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(400, 500, 600));
        var writer = new FakeShotWriter();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);
        screen.Controls.NewShotName = "Lectern";

        await screen.SaveShotAsync();

        Assert.Empty(writer.Calls);
        Assert.Contains("offline", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_fixed_source_is_refused_before_the_writer()
    {
        var writer = new FakeShotWriter();
        var screen = ScreenFactory.Create(
            Stable(1, 2),
            TestConfig.OnlineCommands(),
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);
        screen.Controls.NewShotName = "Lectern";

        await screen.SaveShotAsync();

        Assert.Empty(writer.Calls);
        Assert.True(screen.Controls.IsFixedSource);
    }

    [Fact]
    public async Task An_open_confirmation_blocks_a_save_and_says_so()
    {
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var writer = new FakeShotWriter();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            shotWriter: writer);

        await screen.BeginPanPositiveHoldAsync();
        Assert.True(screen.HasPendingConfirmation);

        screen.Controls.NewShotName = "Lectern";
        await screen.SaveShotAsync();

        Assert.Empty(writer.Calls);
        Assert.Equal(OperatorScreenViewModel.ConfirmationOpenNotice, screen.NoticeText);
    }

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }
}
