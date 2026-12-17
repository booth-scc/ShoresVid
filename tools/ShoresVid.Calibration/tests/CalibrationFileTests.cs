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
    public void The_committed_file_records_the_x4s_and_leaves_the_maki_fixed()
    {
        var file = CalibrationStore.Load(RepoFile());

        Assert.Equal(1, file.SchemaVersion);
        Assert.NotNull(file.MeasuredAt);
        Assert.Equal(["cam-1", "cam-2s", "cam-3", "cam-4"], file.Cameras.Select(c => c.Id));

        var maki = Assert.Single(file.Cameras, c => c.Id == "cam-2s");
        Assert.True(maki.Fixed);
        Assert.Equal("fixed", maki.Status);
        Assert.Null(maki.Mount.HomePanCounts);
        Assert.Null(maki.Mount.HomeTiltCounts);
        Assert.Null(maki.Pan.CountsPerDegree);
        Assert.Null(maki.Tilt.CountsPerDegree);
        Assert.Empty(maki.Zoom.HfovDegrees);
        Assert.Null(maki.Speed.PanDegPerSecondWide);
        Assert.Null(maki.LatencyMs.CommandToMotion);
        Assert.Null(maki.LatencyMs.PositionPollLowerBoundMs);

        foreach (var x4 in file.Cameras.Where(c => c.Id != "cam-2s"))
        {
            Assert.False(x4.Fixed);
            Assert.Contains(x4.Status, new[] { "partial", "calibrated" });
            Assert.Contains(x4.Mount.PositionSpace, new[] { "signed", "unsigned" });
            Assert.NotNull(x4.Mount.HomePanCounts);
            Assert.NotNull(x4.Mount.HomeTiltCounts);
            Assert.True(x4.Pan.CountsPerDegree > 0);
            Assert.True(x4.Tilt.CountsPerDegree > 0);
            Assert.NotNull(x4.Pan.MinCounts);
            Assert.NotNull(x4.Pan.MaxCounts);

            // The HFOV table and the optical delay still come from the operator session; the
            // sweep measures neither.
            Assert.Empty(x4.Zoom.HfovDegrees);
            Assert.True(x4.Zoom.HfovEstimateDegrees.Count >= 3);
            Assert.Equal(60, x4.Zoom.HfovEstimateDegrees[0].Hfov);
            Assert.Equal(3.5, x4.Zoom.HfovEstimateDegrees[^1].Hfov);
            Assert.NotNull(x4.Zoom.HfovEstimateSource);

            // A speed sweep fills every axis and names its method, or fills nothing at all: an
            // unswept camera must not borrow the estimate into the measured fields.
            Assert.True(
                SpeedIsUnmeasured(x4.Speed) || SpeedIsMeasured(x4.Speed),
                $"{x4.Id} mixes measured and unmeasured speed fields");

            // The cap the app falls back to stays a separate, labelled estimate either way.
            Assert.NotNull(x4.SpeedEstimate);
            Assert.True(x4.SpeedEstimate.PanDegPerSecondWide > 0);
            Assert.Contains("Not measured", x4.SpeedEstimate.Source);
            Assert.Null(x4.LatencyMs.CommandToMotion);
            Assert.NotNull(x4.LatencyMs.PositionPollLowerBoundMs);
            Assert.NotNull(x4.LatencyMs.AbsolutePositionAccuracyCounts);

            // A range-derived fit assumes linearity and has no operator samples; neither may be
            // recorded as if it had been tested.
            if (x4.Pan.Derivation?.StartsWith("mechanical-range", StringComparison.Ordinal) == true)
            {
                Assert.Null(x4.Pan.LinearAtExtremes);
                Assert.Null(x4.Pan.Samples);
                Assert.Null(x4.Tilt.LinearAtExtremes);
                Assert.Null(x4.Tilt.Samples);
            }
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
                    camera.GetProperty(axis).TryGetProperty(key, out _),
                    $"{camera.GetProperty("id").GetString()}.{axis}.{key} is missing");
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
            Assert.Equal(
                JsonValueKind.Array,
                camera.GetProperty("zoom").GetProperty("hfovEstimateDegrees").ValueKind);
            Assert.True(camera.GetProperty("zoom").TryGetProperty("hfovEstimateSource", out _));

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

    private static bool SpeedIsUnmeasured(SpeedCalibration speed) =>
        speed.PanDegPerSecondWide is null
        && speed.PanDegPerSecondTele is null
        && speed.TiltDegPerSecondWide is null
        && speed.TiltDegPerSecondTele is null
        && speed.Method is null
        && speed.SpeedCode is null;

    private static bool SpeedIsMeasured(SpeedCalibration speed) =>
        speed.PanDegPerSecondWide > 0
        && speed.PanDegPerSecondTele > 0
        && speed.TiltDegPerSecondWide > 0
        && speed.TiltDegPerSecondTele > 0
        && !string.IsNullOrWhiteSpace(speed.Method)
        && speed.SpeedCode is > 0;
}
