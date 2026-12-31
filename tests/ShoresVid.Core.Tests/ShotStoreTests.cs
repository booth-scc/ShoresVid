using System.Text.Json.Nodes;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Tests;

/// <summary>
/// The save path is a config edit, not a camera command. It must preserve everything it did not
/// touch, refuse a bad name or a non-Camera, and leave the old file intact if the replace fails.
/// </summary>
public class ShotStoreTests
{
    [Fact]
    public void Saving_appends_the_current_position_and_preserves_unknown_fields()
    {
        using var fixture = new ConfigFixture(ConfigJson);

        var result = ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "Lectern close",
            new CameraPosition(400, 500, 600));

        Assert.True(result.Saved, result.Message);
        Assert.Equal("cam-3-lectern-close", result.Shot!.Id);
        Assert.Equal(400, result.Shot.PanCounts);

        var root = JsonNode.Parse(File.ReadAllText(fixture.ConfigPath))!.AsObject();
        Assert.Equal("keep this note", (string)root["_comment"]!);
        Assert.Equal(42, (int)root["future"]!["answer"]!);

        var shots = root["shots"]!.AsArray();
        Assert.Equal(2, shots.Count);
        Assert.Equal("keep me", (string)shots[0]!["note"]!);

        var added = shots[1]!.AsObject();
        Assert.Equal("cam-3-lectern-close", (string)added["id"]!);
        Assert.Equal("cam-3", (string)added["cameraId"]!);
        Assert.Equal("Lectern close", (string)added["name"]!);
        Assert.Equal(400, (int)added["panCounts"]!);
        Assert.Equal(500, (int)added["tiltCounts"]!);
        Assert.Equal(600, (int)added["zoomCounts"]!);

        var reloaded = ConfigLoader.Load(fixture.ConfigPath);
        Assert.True(reloaded.IsValid, reloaded.DescribeErrors());
        Assert.Contains(
            reloaded.Config!.Shots,
            shot => shot.Id == "cam-3-lectern-close" &&
                    shot.PanCounts == 400 &&
                    shot.TiltCounts == 500 &&
                    shot.ZoomCounts == 600);
    }

    [Fact]
    public void Saving_records_a_declared_shot_size_and_leaves_it_unset_when_none_is_given()
    {
        using var fixture = new ConfigFixture(ConfigJson);

        var withSize = ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "Waist",
            new CameraPosition(400, 500, 600),
            ShotSize.Waist);
        var withoutSize = ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "Full",
            new CameraPosition(410, 510, 610));

        Assert.True(withSize.Saved, withSize.Message);
        Assert.Equal(ShotSize.Waist, withSize.Shot!.Size);
        Assert.True(withoutSize.Saved, withoutSize.Message);
        Assert.Null(withoutSize.Shot!.Size);

        var root = JsonNode.Parse(File.ReadAllText(fixture.ConfigPath))!.AsObject();
        var shots = root["shots"]!.AsArray();
        Assert.Equal("waist", (string)shots[1]!["size"]!);
        Assert.Null(shots[2]!.AsObject()["size"]);

        var reloaded = ConfigLoader.Load(fixture.ConfigPath);
        Assert.True(reloaded.IsValid, reloaded.DescribeErrors());
        Assert.Equal(ShotSize.Waist, reloaded.Config!.Shots[1].Size);
        Assert.Null(reloaded.Config.Shots[2].Size);
    }

    [Fact]
    public void A_duplicate_name_on_the_same_camera_is_refused_and_the_file_is_unchanged()
    {
        using var fixture = new ConfigFixture(ConfigJson);
        Assert.True(ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "Waist",
            new CameraPosition(1, 2, 3)).Saved);

        var before = File.ReadAllBytes(fixture.ConfigPath);
        var result = ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "  waist ",
            new CameraPosition(4, 5, 6));

        Assert.False(result.Saved);
        Assert.Equal(ShotSaveStatus.DuplicateName, result.Status);
        Assert.Contains("already has a shot", result.Message);
        Assert.Equal(before, File.ReadAllBytes(fixture.ConfigPath));
    }

    [Fact]
    public void A_blank_name_is_refused_and_the_file_is_unchanged()
    {
        using var fixture = new ConfigFixture(ConfigJson);
        var before = File.ReadAllBytes(fixture.ConfigPath);

        var result = ShotStore.Save(
            fixture.ConfigPath,
            "cam-3",
            "   ",
            new CameraPosition(1, 2, 3));

        Assert.False(result.Saved);
        Assert.Equal(ShotSaveStatus.BlankName, result.Status);
        Assert.Equal(before, File.ReadAllBytes(fixture.ConfigPath));
    }

    [Fact]
    public void A_fixed_source_and_an_unknown_camera_are_both_refused()
    {
        using var fixture = new ConfigFixture(ConfigJson);

        var fixedSource = ShotStore.Save(
            fixture.ConfigPath,
            "cam-2s",
            "Maki close",
            new CameraPosition(1, 2, 3));
        var unknown = ShotStore.Save(
            fixture.ConfigPath,
            "cam-9",
            "Nowhere",
            new CameraPosition(1, 2, 3));

        Assert.Equal(ShotSaveStatus.NotACamera, fixedSource.Status);
        Assert.Contains("fixed source", fixedSource.Message);
        Assert.Equal(ShotSaveStatus.CameraNotFound, unknown.Status);
        Assert.Contains("cam-9", unknown.Message);
    }

    [Fact]
    public void An_unavailable_position_is_refused()
    {
        using var fixture = new ConfigFixture(ConfigJson);

        var result = ShotStore.Save(fixture.ConfigPath, "cam-3", "Waist", position: null);

        Assert.False(result.Saved);
        Assert.Equal(ShotSaveStatus.UnavailablePosition, result.Status);
        Assert.Contains("not reported", result.Message);
    }

    [Fact]
    public void A_replace_that_fails_leaves_the_old_file_byte_for_byte()
    {
        using var fixture = new ConfigFixture(ConfigJson);
        var before = File.ReadAllBytes(fixture.ConfigPath);

        // A reader sharing only read access makes File.Replace fail. The point is the failure
        // path: nothing may be written through the old file.
        using (new FileStream(
            fixture.ConfigPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read))
        {
            var result = ShotStore.Save(
                fixture.ConfigPath,
                "cam-3",
                "Waist",
                new CameraPosition(1, 2, 3));

            Assert.False(result.Saved);
            Assert.Equal(ShotSaveStatus.WriteFailed, result.Status);
            Assert.Equal(before, File.ReadAllBytes(fixture.ConfigPath));
        }

        Assert.Empty(Directory.GetFiles(fixture.Root, "*.tmp", SearchOption.AllDirectories));
    }

    private const string ConfigJson = """
        {
          "schemaVersion": 1,
          "_comment": "keep this note",
          "future": { "answer": 42 },
          "switcher": { "host": "192.168.10.159", "port": 9910 },
          "cameras": [
            {
              "id": "cam-3",
              "name": "Cam-3",
              "model": "BirdDog X4 Ultra",
              "host": "192.168.10.149",
              "kind": "ptz",
              "switcherInput": 3,
              "ndiName": "CAM3 (NDI)"
            },
            {
              "id": "cam-2s",
              "name": "Cam-2S Maki",
              "model": "Maki Ultra",
              "host": "192.168.10.137",
              "kind": "fixed",
              "switcherInput": 2,
              "ndiName": "MAKI (NDI)"
            }
          ],
          "calibrationFile": "calibration/cameras.json",
          "shots": [
            {
              "id": "cam-3-existing",
              "cameraId": "cam-3",
              "name": "Wide",
              "panCounts": 100,
              "tiltCounts": 200,
              "zoomCounts": 300,
              "note": "keep me"
            }
          ],
          "previews": { "bandwidth": 0 },
          "ui": { "kiosk": false },
          "logging": { "level": "Information" }
        }
        """;
}
