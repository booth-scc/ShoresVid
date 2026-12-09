using System.Text.Json;
using ShoresVid.Calibration.Calibration;
using Xunit;

namespace ShoresVid.Calibration.Tests;

public class CalibrationFileTests
{
    private static string RepoFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "calibration", "cameras.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("calibration/cameras.json not found above the test output.");
    }

    [Fact]
    public void The_committed_file_has_all_four_cameras_and_no_measurements_yet()
    {
        var file = CalibrationStore.Load(RepoFile());

        Assert.Equal(1, file.SchemaVersion);
        Assert.Null(file.MeasuredAt);
        Assert.Equal(["cam-1", "cam-2s", "cam-3", "cam-4"], file.Cameras.Select(c => c.Id));

        foreach (var camera in file.Cameras)
        {
            Assert.Null(camera.Mount.HomePanCounts);
            Assert.Null(camera.Mount.HomeTiltCounts);
            Assert.Null(camera.Pan.CountsPerDegree);
            Assert.Null(camera.Tilt.CountsPerDegree);
            Assert.Empty(camera.Zoom.HfovDegrees);
            Assert.Null(camera.Speed.PanDegPerSecondWide);
            Assert.Null(camera.LatencyMs.CommandToMotion);
            Assert.Null(camera.LatencyMs.PositionPollLowerBoundMs);
            Assert.Null(camera.LatencyMs.AbsolutePositionAccuracyCounts);
        }
    }

    [Fact]
    public void The_maki_is_marked_fixed_and_the_x4s_carry_labelled_reference_defaults()
    {
        var file = CalibrationStore.Load(RepoFile());

        var maki = Assert.Single(file.Cameras, c => c.Id == "cam-2s");
        Assert.True(maki.Fixed);
        Assert.Equal("Maki Ultra", maki.Model);
        Assert.Equal("192.168.10.137", maki.Ip);
        Assert.Null(maki.ReferenceDefaults);

        foreach (var x4 in file.Cameras.Where(c => c.Id != "cam-2s"))
        {
            Assert.False(x4.Fixed);
            Assert.Equal("BirdDog X4 Ultra", x4.Model);
            var defaults = Assert.IsType<ReferenceDefaults>(x4.ReferenceDefaults);
            Assert.Contains("none of these are measurements", defaults.Note, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("countsPerDegree")]
    [InlineData("minCounts")]
    [InlineData("maxCounts")]
    [InlineData("linearAtExtremes")]
    public void Every_axis_has_the_shared_contract_keys(string key)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFile()));

        foreach (var camera in document.RootElement.GetProperty("cameras").EnumerateArray())
        {
            foreach (var axis in new[] { "pan", "tilt" })
            {
                Assert.True(
                    camera.GetProperty(axis).TryGetProperty(key, out var value),
                    $"{camera.GetProperty("id").GetString()}.{axis}.{key} is missing");
                Assert.Equal(JsonValueKind.Null, value.ValueKind);
            }
        }
    }

    [Fact]
    public void Every_camera_has_the_shared_mount_zoom_speed_and_latency_keys()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFile()));

        foreach (var camera in document.RootElement.GetProperty("cameras").EnumerateArray())
        {
            foreach (var key in new[] { "position", "inverted", "homePanCounts", "homeTiltCounts" })
            {
                Assert.True(camera.GetProperty("mount").TryGetProperty(key, out _), key);
            }

            Assert.True(camera.GetProperty("zoom").TryGetProperty("maxPosition", out _));
            Assert.Equal(JsonValueKind.Array, camera.GetProperty("zoom").GetProperty("hfovDegrees").ValueKind);

            foreach (var key in new[]
                     {
                         "panDegPerSecondWide", "panDegPerSecondTele",
                         "tiltDegPerSecondWide", "tiltDegPerSecondTele",
                     })
            {
                Assert.True(camera.GetProperty("speed").TryGetProperty(key, out _), key);
            }

            foreach (var key in new[]
                     {
                         "commandToMotion", "positionPollLowerBoundMs",
                         "absolutePositionAccuracyCounts",
                     })
            {
                Assert.True(camera.GetProperty("latencyMs").TryGetProperty(key, out _), key);
            }
        }
    }
}
