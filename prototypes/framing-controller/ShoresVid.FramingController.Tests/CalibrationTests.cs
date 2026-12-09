using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

// The calibration contract is shared with the calibration ticket: a cameras.json with
// per-camera counts/degree, limits, HFOV table, speeds and latency. It does not exist
// yet (cameras are offline), so the loader must fall back loudly to the reference app's
// PTZOptics numbers and must keep working when individual values are null.
public class CalibrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "framing-controller-tests-" + Guid.NewGuid().ToString("n"));

    public CalibrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteFile(string json)
    {
        var path = Path.Combine(_dir, "cameras.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Missing_file_yields_the_labelled_PTZOptics_reference_defaults()
    {
        var set = CalibrationSet.Load(Path.Combine(_dir, "does-not-exist.json"));

        Assert.Equal(CalibrationSource.MissingFile, set.Source);
        var camera = Assert.Single(set.Cameras);
        Assert.True(camera.UsesReferenceDefaults);
        Assert.Equal(14.4, camera.Pan.CountsPerDegree);
        Assert.Equal(14.4, camera.Tilt.CountsPerDegree);
        Assert.Equal(58.0, camera.Zoom.HfovDegrees[0].Hfov);
        Assert.Equal(20, camera.Zoom.OpticalZoomApproximation, 6);
        Assert.Equal(110, camera.Latency.CommandToMotion.TotalMilliseconds);
    }

    [Fact]
    public void A_calibrated_camera_file_is_read_field_for_field()
    {
        var path = WriteFile("""
        {
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "ip": "192.168.10.183",
              "fixed": false,
              "status": "partial",
              "mount": { "position": "back left", "inverted": true, "homePanCounts": 100, "homeTiltCounts": -50 },
              "pan": { "countsPerDegree": 192.75, "minCounts": -32767, "maxCounts": 32767 },
              "tilt": { "countsPerDegree": 192.75, "minCounts": -5790, "maxCounts": 17370 },
              "zoom": {
                "maxPosition": 16384,
                "hfovDegrees": [
                  { "position": 0, "hfov": 60 },
                  { "position": 16384, "hfov": 3.5 }
                ]
              },
              "speed": {
                "panDegPerSecondWide": 80, "panDegPerSecondTele": 1.7,
                "tiltDegPerSecondWide": 60, "tiltDegPerSecondTele": 1.7
              },
              "latencyMs": { "commandToMotion": 180, "absolutePositionAccuracyCounts": 12 }
            }
          ]
        }
        """);

        var set = CalibrationSet.Load(path);

        Assert.Equal(CalibrationSource.File, set.Source);
        var camera = Assert.Single(set.Cameras);
        Assert.False(camera.UsesReferenceDefaults);
        Assert.Equal("cam-1", camera.Id);
        Assert.Equal("192.168.10.183", camera.Ip);
        Assert.Equal("partial", camera.Status);
        Assert.False(camera.Fixed);
        Assert.True(camera.Mount.Inverted);
        Assert.Equal(100, camera.Mount.HomePanCounts);
        Assert.Equal(192.75, camera.Pan.CountsPerDegree);
        Assert.Equal(-32767, camera.Pan.MinCounts);
        Assert.Equal(16384, camera.Zoom.MaxPosition);
        Assert.Equal(3.5, camera.Zoom.HfovDegrees[^1].Hfov);
        Assert.Equal(80, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(180, camera.Latency.CommandToMotion.TotalMilliseconds);
    }

    [Fact]
    public void Null_fields_fall_back_per_field_without_losing_the_calibrated_ones()
    {
        var path = WriteFile("""
        {
          "cameras": [
            {
              "id": "cam-2",
              "model": null,
              "ip": "192.168.10.149",
              "mount": { "position": null, "inverted": false, "homePanCounts": 0, "homeTiltCounts": 0 },
              "pan": { "countsPerDegree": null, "minCounts": null, "maxCounts": null },
              "tilt": { "countsPerDegree": 160, "minCounts": null, "maxCounts": null },
              "zoom": { "maxPosition": null, "hfovDegrees": null },
              "speed": { "panDegPerSecondWide": null, "panDegPerSecondTele": null,
                         "tiltDegPerSecondWide": null, "tiltDegPerSecondTele": null },
              "latencyMs": { "commandToMotion": null, "absolutePositionAccuracyCounts": null }
            }
          ]
        }
        """);

        var set = CalibrationSet.Load(path);

        var camera = Assert.Single(set.Cameras);
        Assert.True(camera.UsesReferenceDefaults);
        Assert.Equal("192.168.10.149", camera.Ip);
        Assert.Equal(14.4, camera.Pan.CountsPerDegree);
        Assert.Equal(160, camera.Tilt.CountsPerDegree);
        Assert.Equal(16384, camera.Zoom.MaxPosition);
        Assert.Equal(58.0, camera.Zoom.HfovDegrees[0].Hfov);
        Assert.Equal(110, camera.Latency.CommandToMotion.TotalMilliseconds);
    }

    [Fact]
    public void Discovery_walks_up_to_the_calibration_file()
    {
        var calibrationDirectory = Path.Combine(_dir, "calibration");
        Directory.CreateDirectory(calibrationDirectory);
        File.WriteAllText(Path.Combine(calibrationDirectory, "cameras.json"), """
        { "cameras": [ { "id": "cam-9" } ] }
        """);

        var nested = Path.Combine(_dir, "prototypes", "framing-controller", "bin");
        Directory.CreateDirectory(nested);

        var set = CalibrationSet.Discover(nested);

        Assert.Equal(CalibrationSource.File, set.Source);
        Assert.Equal("cam-9", set.Cameras[0].Id);
    }

    [Fact]
    public void Zoom_angles_interpolate_between_table_samples()
    {
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 58),
            new HfovSample(16384, 3.175),
        ]);

        Assert.Equal(58, zoom.HfovAt(0), 6);
        Assert.Equal(3.175, zoom.HfovAt(16384), 6);
        Assert.Equal(30.5875, zoom.HfovAt(8192), 6);
        Assert.Equal(0, zoom.PositionForHfov(58), 6);
        Assert.Equal(16384, zoom.PositionForHfov(3.175), 6);
        Assert.Equal(8192, zoom.PositionForHfov(30.5875), 6);
        Assert.Equal(16384, zoom.PositionForHfov(0.5), 6);   // clamps at the mechanical tele end
        Assert.Equal(0, zoom.PositionForHfov(90), 6);        // clamps at the mechanical wide end
    }
}
