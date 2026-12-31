using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Follow;
using ShoresVid.Core.Previews;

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
    public async Task Saving_with_a_size_writes_it_to_the_config_and_reloads_the_guard_for_a_later_manual_zoom_that_retargets_Follow()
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
                """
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
            var clock = new ManualTestClock();
            var switcher = new FakeSwitcher();
            switcher.Stable(1, 3);
            var log = new RecordingLog();
            var transport = new FakeCameraTransport
            {
                CameraId = TestConfig.Cam3,
                LastPosition = new CameraPosition(500, 600, 700),
            };
            var transports = new Dictionary<string, ICameraTransport>(StringComparer.Ordinal)
            {
                [TestConfig.Cam3] = transport,
            };
            var calibration = new CalibrationSet(
                [MeasuredCalibration(TestConfig.Cam3)],
                CalibrationSource.File,
                calibrationPath);
            await using var commands = new CameraCommandService(
                switcher,
                config.Cameras,
                config.Shots,
                transports,
                log,
                clock,
                calibration: calibration);
            using var tap = new PreviewFrameTap(TestConfig.Cam3, clock);
            await using var follow = new FollowRuntime(
                config.Cameras,
                switcher,
                commands,
                new FakePerceptionPort(),
                cameraId => cameraId == TestConfig.Cam3 ? tap : null,
                calibration,
                log,
                clock);
            using var screen = new OperatorScreenViewModel(
                configPath,
                config,
                [],
                switcher,
                new GuardedCameraCommands(commands),
                ScreenFactory.HealthyPreviews(),
                previewsUnavailable: null,
                clock: clock,
                shotWriter: new ConfigShotWriter(),
                log: log,
                follow: follow);

            using (var frame = PreviewFrame.Copy(
                       64,
                       36,
                       64 * 4,
                       NdiFourCC.Bgra,
                       new byte[64 * 4 * 36],
                       clock.GetTimestamp()))
            {
                tap.Publish(frame);
            }

            await screen.StartFollowAsync();
            Assert.Contains("Cam-3", screen.NoticeText);
            Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);

            screen.Controls.NewShotName = "Close lectern";
            screen.Controls.NewShotSize = ShotSize.Close;
            await screen.SaveShotAsync();

            Assert.Contains("Saved", screen.NoticeText);
            var reloaded = ConfigLoader.Load(configPath);
            Assert.True(reloaded.IsValid, reloaded.DescribeErrors());
            var saved = Assert.Single(reloaded.Config!.Shots);
            Assert.Equal(ShotSize.Close, saved.Size);

            // A later manual zoom keeps Follow running and retargets the guard's nearest Shot.
            await screen.ZoomAsync(50);
            Assert.Contains("Close lectern", screen.NoticeText, StringComparison.OrdinalIgnoreCase);
            Assert.True(screen.Follow.Rows.Single(row => row.CameraId == TestConfig.Cam3).IsFollowing);

            // The real Follow runtime tick must see the reloaded Shot and adopt its Close size.
            clock.Advance(TimeSpan.FromMilliseconds(100));
            var state = follow.Snapshot(TestConfig.Cam3);
            Assert.True(state.IsFollowing);
            Assert.Equal(ShotSize.Close, state.ShotSize);
            Assert.Equal(FramingRule.CloseShotScale, state.Rule!.ShotScale);

            screen.Refresh();
            var row = screen.Follow.Rows.Single(item => item.CameraId == TestConfig.Cam3);
            Assert.Contains("close", row.ShotSizeText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, transport.StopCalls);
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

    private static CameraCalibration MeasuredCalibration(string cameraId) =>
        new(
            Id: cameraId,
            Model: "BirdDog X4 Ultra",
            Ip: "127.0.0.1",
            Mount: new CameraMount("test mount", false, HomePanCounts: 0, HomeTiltCounts: 0)
            {
                PositionSpace = "signed",
            },
            Pan: new AxisCalibration(14.4, MinCounts: -2000, MaxCounts: 2000),
            Tilt: new AxisCalibration(14.4, MinCounts: -1000, MaxCounts: 3000),
            Zoom: new ZoomCalibration(16384, [new HfovSample(0, 60), new HfovSample(16384, 3.5)])
            {
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(15, 15, 15, 15),
            Latency: new LatencyCalibration(TimeSpan.FromMilliseconds(180), 0));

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
