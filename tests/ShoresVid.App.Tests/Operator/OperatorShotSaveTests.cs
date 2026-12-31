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
    public async Task Saving_offers_an_optional_size_defaulting_to_unset_and_writes_the_chosen_size()
    {
        var commands = TestConfig.OnlineCommands();
        var writer = new FakeShotWriter();
        var config = TestConfig.Create();
        var saved = new ShotConfig("cam-3-waist-lectern", TestConfig.Cam3, "Lectern", 100, 200, 300, ShotSize.Waist);
        writer.Result = new ShotSaveResult(
            ShotSaveStatus.Saved,
            "Saved “Lectern” on Cam-3 at pan 100 · tilt 200 · zoom 300 counts.",
            saved,
            [.. config.Shots, saved]);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            config: config,
            shotWriter: writer);

        Assert.Null(screen.Controls.NewShotSize);
        Assert.Equal(0, screen.Controls.SelectedShotSizeIndex);
        Assert.Contains(screen.Controls.ShotSizeChoices, choice => choice.Contains("full", StringComparison.Ordinal));
        Assert.Contains(screen.Controls.ShotSizeChoices, choice => choice.Contains("waist", StringComparison.Ordinal));
        Assert.Contains(screen.Controls.ShotSizeChoices, choice => choice.Contains("close", StringComparison.Ordinal));
        Assert.Contains("unset", screen.Controls.ShotSizeChoices[0], StringComparison.OrdinalIgnoreCase);

        screen.Controls.NewShotName = "No size";
        await screen.SaveShotAsync();

        Assert.EndsWith("|unset", Assert.Single(writer.Calls));
        Assert.Null(screen.Controls.NewShotSize);
        Assert.Equal(0, screen.Controls.SelectedShotSizeIndex);

        writer.Result = new ShotSaveResult(
            ShotSaveStatus.Saved,
            "Saved “Lectern” on Cam-3 at pan 100 · tilt 200 · zoom 300 counts.",
            saved,
            [.. config.Shots, saved]);
        screen.Controls.NewShotName = "Lectern";
        screen.Controls.NewShotSize = ShotSize.Waist;
        Assert.Equal(2, screen.Controls.SelectedShotSizeIndex);
        await screen.SaveShotAsync();

        var calls = writer.Calls;
        Assert.Equal(2, calls.Count);
        Assert.EndsWith("|cam-3|Lectern|100,200,300|waist", calls[1]);
        Assert.Null(screen.Controls.NewShotSize);
        Assert.Equal(0, screen.Controls.SelectedShotSizeIndex);
        Assert.Empty(commands.Calls);
    }

    [Fact]
    public async Task Saving_with_a_size_writes_it_to_the_config_and_reloads_it_for_a_later_manual_zoom()
    {
        var root = Path.Combine(Path.GetTempPath(), "shoresvid-save-size-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var calibrationPath = Path.Combine(root, "cameras.json");
            File.WriteAllText(calibrationPath, """{ "schemaVersion": 1, "cameras": [] }""");
            var configPath = Path.Combine(root, "config.json");
            File.WriteAllText(
                configPath,
                $$"""
                {
                  "schemaVersion": 1,
                  "switcher": { "host": "127.0.0.1", "port": 9910 },
                  "cameras": [
                    {
                      "id": "cam-3",
                      "name": "Cam-3",
                      "model": "BirdDog X4 Ultra",
                      "host": "127.0.0.1",
                      "kind": "ptz",
                      "switcherInput": 3,
                      "ndiName": "CAM3 (NDI)"
                    }
                  ],
                  "calibrationFile": "cameras.json",
                  "shots": [],
                  "previews": { "bandwidth": 0 },
                  "ui": { "kiosk": false },
                  "logging": { "level": "Information" }
                }
                """);
            var loaded = ConfigLoader.Load(configPath);
            Assert.True(loaded.IsValid, loaded.DescribeErrors());
            var config = loaded.Config!;
            var shooterConfig = config with
            {
                Cameras =
                [
                    new CameraConfig(
                        TestConfig.Cam3,
                        "Cam-3",
                        "BirdDog X4 Ultra",
                        "127.0.0.1",
                        CameraKind.Ptz,
                        3,
                        "CAM3 (NDI)"),
                ],
            };
            var commands = TestConfig.OnlineCommands();
            var screen = new OperatorScreenViewModel(
                configPath,
                shooterConfig,
                [],
                Stable(1, 3),
                commands,
                ScreenFactory.HealthyPreviews(),
                previewsUnavailable: null,
                clock: new FakeClock(),
                shotWriter: new ConfigShotWriter());
            screen.Controls.NewShotName = "Waist centre";
            screen.Controls.NewShotSize = ShotSize.Waist;

            await screen.SaveShotAsync();

            Assert.True(screen.Controls.HasShots);
            var reloaded = ConfigLoader.Load(configPath);
            Assert.True(reloaded.IsValid, reloaded.DescribeErrors());
            var shot = Assert.Single(reloaded.Config!.Shots);
            Assert.Equal(ShotSize.Waist, shot.Size);
            var guardShots = Assert.Single(commands.ReloadedShots);
            Assert.Equal(ShotSize.Waist, Assert.Single(guardShots).Size);
            Assert.Empty(commands.Calls);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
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
