using System.Text.Json;
using ShoresVid.Calibration.Calibration;
using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

/// <summary>
/// `calibration/cameras.json` is read by two hand-maintained DTOs: the tool's
/// <see cref="CalibrationStore"/> and the prototype's <see cref="CalibrationSet"/>. That duplication
/// is deliberate for throwaway prototypes, and it is exactly why it needs a test: a key added to one
/// copy and not the other is invisible until a field silently reads as null.
///
/// The value tests compare each parsed field with the JSON **text**, not with the other DTO's parsed
/// value: two DTOs that both fail to parse a key would otherwise agree on the same fallback.
/// </summary>
public class CommittedCalibrationCrossSchemaTests
{
    private const string MeasuredFixture = """
    {
      "schemaVersion": 1,
      "measuredAt": "2026-12-01T10:00:00+00:00",
      "tool": "tools/ShoresVid.Calibration",
      "notes": "measured",
      "cameras": [
        {
          "id": "cam-1",
          "model": "BirdDog X4 Ultra",
          "ip": "192.168.10.183",
          "fixed": false,
          "status": "calibrated",
          "notes": "back left",
          "mount": {
            "position": "back left", "inverted": true, "positionSpace": "unsigned",
            "homePanCounts": 33000, "homeTiltCounts": 32768
          },
          "pan": { "countsPerDegree": 192.75, "minCounts": 1000, "maxCounts": 65000 },
          "tilt": { "countsPerDegree": 160.5, "minCounts": 27000, "maxCounts": 38000 },
          "zoom": {
            "maxPosition": 16384, "homePosition": 0, "wideEnd": "high",
            "hfovDegrees": [
              { "position": 0, "hfov": 3.5 },
              { "position": 16384, "hfov": 60 }
            ]
          },
          "speed": {
            "panDegPerSecondWide": 80, "panDegPerSecondTele": 1.7,
            "tiltDegPerSecondWide": 60, "tiltDegPerSecondTele": 2.5,
            "method": "absolute move of at least 20 deg", "speedCode": 10
          },
          "latencyMs": {
            "commandToMotion": 180, "positionPollLowerBoundMs": 24,
            "absolutePositionAccuracyCounts": 12,
            "commandToMotionMethod": "optical: LED + 240 fps phone"
          }
        }
      ]
    }
    """;

    [Fact]
    public void The_committed_file_parses_through_both_DTO_copies_with_the_same_camera_ids()
    {
        var path = RepoFile();

        var toolView = CalibrationStore.Load(path);
        var prototypeView = CalibrationSet.Load(path);

        Assert.Equal(
            toolView.Cameras.Select(c => c.Id),
            prototypeView.Cameras.Select(c => c.Id));

        Assert.Equal(
            toolView.Cameras.Select(c => c.Model),
            prototypeView.Cameras.Select(c => c.Model));

        Assert.Equal(
            toolView.Cameras.Select(c => c.Ip),
            prototypeView.Cameras.Select(c => c.Ip));

        Assert.Equal(
            toolView.Cameras.Select(c => c.Fixed),
            prototypeView.Cameras.Select(c => c.Fixed));
    }

    [Fact]
    public void Measured_values_parse_identically_in_both_DTOs_and_match_the_JSON_text()
    {
        var path = WriteFixture();
        using var document = JsonDocument.Parse(MeasuredFixture);
        var json = document.RootElement.GetProperty("cameras")[0];

        var tool = Assert.Single(CalibrationStore.Load(path).Cameras);
        var prototype = Assert.Single(CalibrationSet.Load(path).Cameras);

        // Identity and mount.
        var mount = json.GetProperty("mount");
        Assert.Equal(String(json, "id"), tool.Id);
        Assert.Equal(String(json, "id"), prototype.Id);
        Assert.Equal(String(json, "model"), prototype.Model);
        Assert.Equal(String(json, "ip"), tool.Ip);
        Assert.Equal(String(json, "ip"), prototype.Ip);
        Assert.Equal(String(mount, "positionSpace"), tool.Mount.PositionSpace);
        Assert.Equal(String(mount, "positionSpace"), prototype.Mount.PositionSpace);
        Assert.Equal(Number(mount, "homePanCounts"), (double?)tool.Mount.HomePanCounts);
        Assert.Equal(Number(mount, "homePanCounts"), (double?)prototype.Mount.HomePanCounts);
        Assert.Equal(Number(mount, "homeTiltCounts"), (double?)prototype.Mount.HomeTiltCounts);
        Assert.Equal(Bool(mount, "inverted"), tool.Mount.Inverted);
        Assert.Equal(Bool(mount, "inverted"), prototype.Mount.Inverted);

        // Axes.
        var pan = json.GetProperty("pan");
        Assert.Equal(Number(pan, "countsPerDegree"), tool.Pan.CountsPerDegree);
        Assert.Equal(Number(pan, "countsPerDegree"), prototype.Pan.CountsPerDegree);
        Assert.Equal(Number(pan, "minCounts"), (double?)tool.Pan.MinCounts);
        Assert.Equal(Number(pan, "minCounts"), prototype.Pan.MinCounts);
        Assert.Equal(Number(pan, "maxCounts"), prototype.Pan.MaxCounts);

        var tilt = json.GetProperty("tilt");
        Assert.Equal(Number(tilt, "countsPerDegree"), prototype.Tilt.CountsPerDegree);
        Assert.Equal(Number(tilt, "minCounts"), prototype.Tilt.MinCounts);
        Assert.Equal(Number(tilt, "maxCounts"), prototype.Tilt.MaxCounts);

        // Zoom, including the direction and home the prototype previously dropped.
        var zoom = json.GetProperty("zoom");
        Assert.Equal(Number(zoom, "maxPosition"), (double?)tool.Zoom.MaxPosition);
        Assert.Equal(Number(zoom, "maxPosition"), prototype.Zoom.MaxPosition);
        Assert.Equal(Number(zoom, "homePosition"), (double?)prototype.Zoom.HomePosition);
        Assert.Equal(String(zoom, "wideEnd"), prototype.Zoom.WideEnd);
        Assert.Equal(2, prototype.Zoom.HfovDegrees.Count);
        Assert.Equal(Number(zoom, "maxPosition"), prototype.Zoom.HfovDegrees[^1].Position);
        Assert.Equal(60, prototype.Zoom.HfovDegrees[^1].Hfov);

        // Speeds and latency.
        var speed = json.GetProperty("speed");
        Assert.Equal(Number(speed, "panDegPerSecondWide"), prototype.Speed.PanDegPerSecondWide);
        Assert.Equal(Number(speed, "panDegPerSecondTele"), tool.Speed.PanDegPerSecondTele);
        Assert.Equal(Number(speed, "tiltDegPerSecondWide"), prototype.Speed.TiltDegPerSecondWide);
        Assert.Equal(Number(speed, "tiltDegPerSecondTele"), prototype.Speed.TiltDegPerSecondTele);

        var latency = json.GetProperty("latencyMs");
        Assert.Equal(Number(latency, "commandToMotion"), prototype.Latency.CommandToMotion?.TotalMilliseconds);
        Assert.Equal(Number(latency, "commandToMotion"), tool.LatencyMs.CommandToMotion);
        Assert.Equal(Number(latency, "positionPollLowerBoundMs"), prototype.Latency.PositionPollLowerBoundMs);
        Assert.Equal(
            Number(latency, "absolutePositionAccuracyCounts"),
            prototype.Latency.AbsolutePositionAccuracyCounts);

        // Everything the file supplied was parsed, so the prototype must consider it measured.
        Assert.Empty(prototype.FallbackFields);
        Assert.Empty(prototype.MissingMeasuredFields);
        Assert.True(prototype.CanDrive);
        Assert.False(prototype.UsesEstimatedGeometry);
    }

    [Fact]
    public void The_x4s_in_the_committed_file_drive_on_estimated_geometry_and_the_maki_stays_fixed()
    {
        var cameras = CalibrationSet.Load(RepoFile()).Cameras;

        foreach (var x4 in cameras.Where(c => c.Id != "cam-2s"))
        {
            Assert.False(x4.Fixed);
            Assert.True(x4.CanDrive, $"{x4.Id} should drive on the declared estimate: " +
                                    string.Join(", ", x4.MissingMeasuredFields));
            Assert.Empty(x4.MissingMeasuredFields);
            Assert.False(x4.UsesReferenceDefaults);
            Assert.True(x4.UsesEstimatedGeometry);

            // The lens is still the declared estimate; the speed sweep replaced the declared cap.
            Assert.Contains(x4.EstimatedFields, field => field.Field == "zoom.hfovEstimateDegrees");
            Assert.DoesNotContain(
                x4.EstimatedFields,
                field => field.Field.StartsWith("speedEstimate", StringComparison.Ordinal));
            Assert.Contains(
                x4.EstimatedFields,
                field => field.Field == "zoom.wideEnd" && field.Source.Contains("ADR 0005"));
            Assert.Equal(60, x4.Zoom.HfovDegrees[0].Hfov);
            Assert.Equal(3.5, x4.Zoom.HfovDegrees[^1].Hfov);
            Assert.Equal("low", x4.Zoom.WideEnd);
            Assert.True(x4.Speed.PanDegPerSecondWide > 0, $"{x4.Id} should use its measured speed");
            Assert.NotNull(x4.Zoom.HfovEstimateSource);
        }

        var maki = Assert.Single(cameras, c => c.Id == "cam-2s");
        Assert.True(maki.Fixed);
        Assert.False(maki.CanDrive);
    }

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

    private static string WriteFixture()
    {
        var path = Path.Combine(
            Path.GetTempPath(), "calibration-fixture-" + Guid.NewGuid().ToString("n") + ".json");
        File.WriteAllText(path, MeasuredFixture);
        return path;
    }

    private static string String(JsonElement parent, string name) =>
        parent.GetProperty(name).GetString()!;

    private static double Number(JsonElement parent, string name) =>
        parent.GetProperty(name).GetDouble();

    private static bool Bool(JsonElement parent, string name) =>
        parent.GetProperty(name).GetBoolean();
}
