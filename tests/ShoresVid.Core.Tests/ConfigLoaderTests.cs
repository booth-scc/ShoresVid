using System.Text.Json;
using System.Text.Json.Nodes;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests;

public class ConfigLoaderTests
{
    [Fact]
    public void A_full_valid_config_round_trips_every_field()
    {
        using var fixture = new ConfigFixture();

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        var config = Assert.IsType<ShoresVidConfig>(result.Config);

        Assert.Equal(1, config.SchemaVersion);
        Assert.Equal("192.168.10.159", config.Switcher.Host);
        Assert.Equal(9910, config.Switcher.Port);

        Assert.Collection(
            config.Cameras,
            cam =>
            {
                Assert.Equal("cam-1", cam.Id);
                Assert.Equal("Cam-1", cam.Name);
                Assert.Equal("BirdDog X4 Ultra", cam.Model);
                Assert.Equal("192.168.10.183", cam.Host);
                Assert.Equal(CameraKind.Ptz, cam.Kind);
                Assert.Equal(1, cam.SwitcherInput);
                Assert.Equal("CAM-1 (BirdDog X4 Ultra)", cam.NdiName);
            },
            cam =>
            {
                Assert.Equal("cam-2s", cam.Id);
                Assert.Equal(CameraKind.Fixed, cam.Kind);
                Assert.Equal(2, cam.SwitcherInput);
            },
            cam =>
            {
                Assert.Equal("cam-3", cam.Id);
                Assert.Equal(CameraKind.Ptz, cam.Kind);
                Assert.Equal(3, cam.SwitcherInput);
            },
            cam =>
            {
                Assert.Equal("cam-4", cam.Id);
                Assert.Equal(CameraKind.Ptz, cam.Kind);
                Assert.Equal(4, cam.SwitcherInput);
            });

        Assert.Equal(Path.Combine(fixture.Root, "calibration", "cameras.json"), result.CalibrationPath);

        Assert.Collection(
            config.Shots,
            shot =>
            {
                Assert.Equal("cam-1-wide", shot.Id);
                Assert.Equal("cam-1", shot.CameraId);
                Assert.Equal("Wide", shot.Name);
                Assert.Equal(-1200, shot.PanCounts);
                Assert.Equal(340, shot.TiltCounts);
                Assert.Equal(0, shot.ZoomCounts);
            },
            shot =>
            {
                Assert.Equal("cam-3-waist", shot.Id);
                Assert.Equal("cam-3", shot.CameraId);
                Assert.Equal("Waist – centre", shot.Name);
                Assert.Null(shot.PanCounts);
                Assert.Null(shot.TiltCounts);
                Assert.Null(shot.ZoomCounts);
            });

        Assert.Equal(0, config.Previews.Bandwidth);
        Assert.True(config.Ui.Kiosk);
        Assert.Equal(LogLevel.Information, config.Logging.Level);
    }

    [Fact]
    public void The_shipped_example_is_a_valid_config()
    {
        using var fixture = new ConfigFixture();
        var examplePath = Path.Combine(AppContext.BaseDirectory, "docs", "config", "example.json");
        var example = JsonNode.Parse(File.ReadAllText(examplePath))!.AsObject();
        example["calibrationFile"] = fixture.CalibrationPath;
        fixture.WriteConfig(example.ToJsonString());

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        var config = Assert.IsType<ShoresVidConfig>(result.Config);
        Assert.Equal(4, config.Cameras.Count);
        Assert.Equal(2, config.Shots.Count);
        Assert.All(config.Shots, shot =>
            Assert.Equal(CameraKind.Ptz, config.Cameras.Single(camera => camera.Id == shot.CameraId).Kind));
    }

    [Fact]
    public void A_shot_with_a_declared_size_loads_it_and_an_absent_size_stays_unset()
    {
        using var fixture = new ConfigFixture();
        var root = JsonNode.Parse(ConfigFixture.ValidJson)!.AsObject();
        root["shots"]![0]!["size"] = "waist";
        fixture.WriteConfig(root.ToJsonString());

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        var config = Assert.IsType<ShoresVidConfig>(result.Config);
        Assert.Equal(ShotSize.Waist, config.Shots[0].Size);
        Assert.Null(config.Shots[1].Size);
    }

    [Fact]
    public void The_shipped_example_exercises_the_optional_shot_size()
    {
        using var fixture = new ConfigFixture();
        var examplePath = Path.Combine(AppContext.BaseDirectory, "docs", "config", "example.json");
        var example = JsonNode.Parse(File.ReadAllText(examplePath))!.AsObject();
        example["calibrationFile"] = fixture.CalibrationPath;
        fixture.WriteConfig(example.ToJsonString());

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        Assert.Contains(result.Config!.Shots, shot => shot.Size is not null);
    }

    [Fact]
    public void An_absolute_calibration_path_is_used_as_written()
    {
        using var fixture = new ConfigFixture();
        fixture.WriteConfig(ConfigFixture.ValidJson.Replace(
            "\"calibration/cameras.json\"",
            System.Text.Json.JsonSerializer.Serialize(fixture.CalibrationPath),
            StringComparison.Ordinal));

        var result = ConfigLoader.Load(fixture.ConfigPath);

        Assert.True(result.IsValid, result.DescribeErrors());
        Assert.Equal(fixture.CalibrationPath, result.CalibrationPath);
    }
}
