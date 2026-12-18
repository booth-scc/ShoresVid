using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

// The calibration contract is shared with the calibration ticket: a cameras.json with
// per-camera counts/degree, limits, HFOV table, speeds, latency, position space and mount. A file
// with no measurements falls back loudly to the reference app's PTZOptics numbers and is not
// drivable; a file with declared estimates (ADR 0005) is drivable and flagged as estimated.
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

        // The placeholder has no latency of its own: the 100 ms preview budget is applied by
        // ControllerOptions, not smuggled into a calibration file.
        Assert.Null(camera.Latency.CommandToMotion);

        // Everything drive-relevant is a placeholder, so it must not claim to be drivable.
        Assert.False(camera.CanDrive);
        Assert.NotEmpty(camera.FallbackFields);
        Assert.Contains("pan.countsPerDegree", camera.MissingMeasuredFields);
        Assert.Contains("zoom.wideEnd", camera.MissingMeasuredFields);
    }

    [Fact]
    public void A_fully_measured_camera_file_is_read_field_for_field_and_can_be_driven()
    {
        var path = WriteFile("""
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
              "status": "partial",
              "notes": "back left",
              "mount": {
                "position": "back left", "inverted": true, "positionSpace": "signed",
                "homePanCounts": 100, "homeTiltCounts": -50
              },
              "pan": {
                "countsPerDegree": 192.75, "minCounts": -32767, "maxCounts": 32767,
                "linearAtExtremes": true, "derivation": "operator-protractor least-squares fit",
                "maxResidualDegrees": 0.2, "samples": 9
              },
              "tilt": {
                "countsPerDegree": 192.75, "minCounts": -5790, "maxCounts": 17370,
                "linearAtExtremes": true, "derivation": "operator-protractor least-squares fit",
                "maxResidualDegrees": 0.3, "samples": 9
              },
              "zoom": {
                "maxPosition": 16384, "homePosition": 0, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 80, "panDegPerSecondTele": 1.7,
                "tiltDegPerSecondWide": 60, "tiltDegPerSecondTele": 1.7,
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
        """);

        var set = CalibrationSet.Load(path);

        Assert.Equal(CalibrationSource.File, set.Source);
        var camera = Assert.Single(set.Cameras);
        Assert.Equal("cam-1", camera.Id);
        Assert.Equal("192.168.10.183", camera.Ip);
        Assert.Equal("partial", camera.Status);
        Assert.False(camera.Fixed);
        Assert.True(camera.Mount.Inverted);
        Assert.Equal("signed", camera.Mount.PositionSpace);
        Assert.Equal(100, camera.Mount.HomePanCounts);
        Assert.Equal(192.75, camera.Pan.CountsPerDegree);
        Assert.Equal(-32767, camera.Pan.MinCounts);
        Assert.Equal(16384, camera.Zoom.MaxPosition);
        Assert.Equal(0, camera.Zoom.HomePosition);
        Assert.Equal("low", camera.Zoom.WideEnd);
        Assert.Equal(3.5, camera.Zoom.HfovDegrees[^1].Hfov);
        Assert.Equal(80, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(180, camera.Latency.CommandToMotion!.Value.TotalMilliseconds);
        Assert.Equal(24, camera.Latency.PositionPollLowerBoundMs);

        Assert.Empty(camera.FallbackFields);
        Assert.Empty(camera.MissingMeasuredFields);
        Assert.True(camera.CanDrive);
        Assert.False(camera.UsesReferenceDefaults);
        Assert.False(camera.UsesEstimatedGeometry);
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
              "latencyMs": { "commandToMotion": null, "positionPollLowerBoundMs": 31,
                             "absolutePositionAccuracyCounts": null }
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
        Assert.Null(camera.Latency.CommandToMotion);
        Assert.Equal(31, camera.Latency.PositionPollLowerBoundMs);

        // The placeholder numbers are for drawing, not driving: the file never supplied them.
        Assert.False(camera.CanDrive);
        Assert.Contains("pan.countsPerDegree", camera.MissingMeasuredFields);
        Assert.Contains("zoom.hfovDegrees", camera.MissingMeasuredFields);
        Assert.Contains("mount.positionSpace", camera.MissingMeasuredFields);
        Assert.Contains("zoom.wideEnd", camera.MissingMeasuredFields);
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
    public void Partial_measured_speed_wins_per_field_and_estimated_fields_carry_their_source()
    {
        const string speedSource = "assumed conservative cap fixture; not measured";
        var path = WriteFile($$"""
        {
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "position": "back left", "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14.2, "panDegPerSecondTele": null,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": null
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "{{speedSource}}"
              }
            }
          ]
        }
        """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.True(camera.CanDrive);
        Assert.Empty(camera.FallbackFields);
        Assert.True(camera.UsesEstimatedGeometry);
        Assert.Equal(14.2, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(15, camera.Speed.PanDegPerSecondTele);
        Assert.Equal(12.2, camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(15, camera.Speed.TiltDegPerSecondTele);
        Assert.Equal(
            ["speedEstimate.panDegPerSecondTele", "speedEstimate.tiltDegPerSecondTele"],
            camera.EstimatedFields.Select(field => field.Field).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.All(camera.EstimatedFields, field => Assert.Equal(speedSource, field.Source));
    }

    [Fact]
    public void Non_positive_measured_speed_uses_a_positive_declared_estimate()
    {
        const string speedSource = "assumed conservative cap fixture; not measured";
        var path = WriteFile($$"""
        {
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "position": "back left", "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 0, "panDegPerSecondTele": -1,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 11
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "{{speedSource}}"
              }
            }
          ]
        }
        """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.True(camera.CanDrive);
        Assert.Equal(15, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(15, camera.Speed.PanDegPerSecondTele);
        Assert.Equal(12.2, camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(11, camera.Speed.TiltDegPerSecondTele);
        Assert.Equal(
            ["speedEstimate.panDegPerSecondTele", "speedEstimate.panDegPerSecondWide"],
            camera.EstimatedFields.Select(field => field.Field).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Zero_measured_speed_with_no_estimate_is_kept_and_refused_by_the_drive_gate()
    {
        var path = WriteFile("""
        {
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "position": "back left", "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 0, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 11
              }
            }
          ]
        }
        """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.Equal(0, camera.Speed.PanDegPerSecondWide);
        Assert.False(camera.CanDrive);
        Assert.Contains("speed.panDegPerSecondWide", camera.MissingMeasuredFields);
        Assert.DoesNotContain("speed.panDegPerSecondWide", camera.FallbackFields);
        Assert.False(camera.UsesEstimatedGeometry);
        Assert.Empty(camera.EstimatedFields);
    }

    [Fact]
    public void A_single_measured_HFOV_point_wins_over_the_estimate_and_refuses_as_incomplete()
    {
        var path = WriteFile("""
        {
          "cameras": [
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "position": "back left", "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 58 } ],
                "hfovEstimateDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14.2, "panDegPerSecondTele": 14.0,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 12.0
              }
            }
          ]
        }
        """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.Single(camera.Zoom.HfovDegrees);
        Assert.Equal(58, camera.Zoom.HfovDegrees[0].Hfov);
        Assert.False(camera.UsesEstimatedGeometry);
        Assert.Empty(camera.EstimatedFields);
        Assert.Empty(camera.FallbackFields);
        Assert.False(camera.CanDrive);
        Assert.Contains("zoom.hfovDegrees", camera.MissingMeasuredFields);
    }

    [Fact]
    public void Zoom_angles_interpolate_between_table_samples_when_0_is_wide()
    {
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 58),
            new HfovSample(16384, 3.175),
        ])
        { WideEnd = "low" };

        Assert.Equal(58, zoom.HfovAt(0), 6);
        Assert.Equal(3.175, zoom.HfovAt(16384), 6);
        Assert.Equal(30.5875, zoom.HfovAt(8192), 6);
        Assert.Equal(0, zoom.PositionForHfov(58), 6);
        Assert.Equal(16384, zoom.PositionForHfov(3.175), 6);
        Assert.Equal(8192, zoom.PositionForHfov(30.5875), 6);
        Assert.Equal(16384, zoom.PositionForHfov(0.5), 6);   // clamps at the mechanical tele end
        Assert.Equal(0, zoom.PositionForHfov(90), 6);        // clamps at the mechanical wide end
    }

    [Fact]
    public void Zoom_interpolation_works_when_the_wide_end_is_at_the_high_position()
    {
        // Research §4.2: which end of 0..max is wide is OUTSTANDING. The table can run either way.
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 3.5),
            new HfovSample(16384, 60),
        ])
        { WideEnd = "high" };

        Assert.Equal(3.5, zoom.HfovAt(0), 6);
        Assert.Equal(60, zoom.HfovAt(16384), 6);
        Assert.Equal(16384, zoom.PositionForHfov(60), 6);
        Assert.Equal(0, zoom.PositionForHfov(3.5), 6);
        Assert.Equal(0, zoom.PositionForHfov(1), 6);       // clamps at the tele end, position 0
        Assert.Equal(16384, zoom.PositionForHfov(90), 6);  // clamps at the wide end, position max
        Assert.Equal(16384, zoom.WidePosition, 6);
        Assert.Equal(0, zoom.TelePosition, 6);
    }

    [Fact]
    public void Asking_for_a_zoom_position_without_an_observed_wide_end_is_refused()
    {
        var zoom = new ZoomCalibration(16384,
        [
            new HfovSample(0, 60),
            new HfovSample(16384, 3.5),
        ]);

        Assert.False(zoom.IsDirectionKnown);
        var error = Assert.Throws<InvalidOperationException>(() => zoom.PositionForHfov(10));
        Assert.Contains("wideEnd", error.Message);
    }
}
