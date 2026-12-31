using System.Text.Json;
using System.Text.Json.Nodes;
using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

// The production Follow loader reads the shared calibration contract in calibration/schema.md.
// A null means "not measured": unlike the throwaway prototype it never substitutes the reference
// placeholders, and a declared estimate (ADR 0005) is allowed only when labelled and sourced.
public class CalibrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "shoresvid-follow-calibration-" + Guid.NewGuid().ToString("n"));

    public CalibrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteFile(string json)
    {
        var path = Path.Combine(_dir, "cameras.json");
        File.WriteAllText(path, json);
        return path;
    }

    private string WriteCameras(string cameraEntryJson) =>
        WriteFile($$"""
        {
          "schemaVersion": 1,
          "cameras": [ {{cameraEntryJson}} ]
        }
        """);

    [Fact]
    public void A_missing_file_never_yields_reference_placeholders()
    {
        var set = CalibrationSet.Load(Path.Combine(_dir, "does-not-exist.json"));

        Assert.Equal(CalibrationSource.MissingFile, set.Source);
        Assert.Empty(set.Cameras);
        Assert.Null(set.Find("cam-1"));
    }

    [Fact]
    public void A_fully_measured_camera_file_is_read_field_for_field_and_can_be_driven()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "ip": "192.168.10.183",
              "fixed": false,
              "status": "partial",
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
        Assert.Equal(-50, camera.Mount.HomeTiltCounts);
        Assert.Equal(192.75, camera.Pan.CountsPerDegree);
        Assert.Equal(-32767, camera.Pan.MinCounts);
        Assert.Equal(16384, camera.Zoom.MaxPosition);
        Assert.Equal(0, camera.Zoom.HomePosition);
        Assert.Equal("low", camera.Zoom.WideEnd);
        Assert.False(camera.Zoom.HfovIsEstimated);
        Assert.Equal(3.5, camera.Zoom.HfovDegrees[^1].Hfov);
        Assert.Equal(80, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(180, camera.Latency.CommandToMotion!.Value.TotalMilliseconds);
        Assert.Equal(24, camera.Latency.PositionPollLowerBoundMs);

        Assert.Empty(camera.MissingMeasuredFields);
        Assert.True(camera.CanDrive);
        Assert.False(camera.UsesEstimatedGeometry);
        Assert.Empty(camera.EstimatedFields);
    }

    [Fact]
    public void Null_fields_stay_unmeasured_and_the_drive_gate_names_every_missing_field()
    {
        var path = WriteCameras("""
            {
              "id": "cam-2",
              "model": null,
              "ip": "192.168.10.149",
              "mount": { "position": null, "inverted": null, "homePanCounts": null, "homeTiltCounts": null },
              "pan": { "countsPerDegree": null, "minCounts": null, "maxCounts": null },
              "tilt": { "countsPerDegree": null, "minCounts": null, "maxCounts": null },
              "zoom": { "maxPosition": null, "hfovDegrees": [], "hfovEstimateDegrees": [] },
              "speed": { "panDegPerSecondWide": null, "panDegPerSecondTele": null,
                         "tiltDegPerSecondWide": null, "tiltDegPerSecondTele": null },
              "latencyMs": { "commandToMotion": null, "positionPollLowerBoundMs": 140.4,
                             "absolutePositionAccuracyCounts": null }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        // No reference placeholders were substituted for the missing measurements.
        Assert.Null(camera.Pan.CountsPerDegree);
        Assert.Null(camera.Tilt.CountsPerDegree);
        Assert.Null(camera.Zoom.MaxPosition);
        Assert.Empty(camera.Zoom.HfovDegrees);
        Assert.Null(camera.Speed.PanDegPerSecondWide);
        Assert.Null(camera.Latency.CommandToMotion);
        Assert.Equal(140.4, camera.Latency.PositionPollLowerBoundMs);

        Assert.False(camera.CanDrive);
        var missing = camera.MissingMeasuredFields;
        foreach (var field in new[]
                 {
                     "mount.positionSpace", "mount.inverted", "mount.homePanCounts", "mount.homeTiltCounts",
                     "pan.countsPerDegree", "pan.minCounts", "pan.maxCounts", "pan.travel",
                     "tilt.countsPerDegree", "tilt.minCounts", "tilt.maxCounts", "tilt.travel",
                     "zoom.maxPosition", "zoom.hfovDegrees", "zoom.wideEnd",
                     "speed.panDegPerSecondWide", "speed.panDegPerSecondTele",
                     "speed.tiltDegPerSecondWide", "speed.tiltDegPerSecondTele",
                 })
        {
            Assert.Contains(field, missing);
        }

        var readiness = camera.DescribeReadiness();
        Assert.Contains("missing", readiness);
        Assert.Contains("pan.countsPerDegree", readiness);
    }

    [Fact]
    public void The_committed_file_drives_the_X4s_on_estimated_geometry_and_never_the_Maki()
    {
        var cameras = CalibrationSet.Load(RepoFile()).Cameras;

        foreach (var x4 in cameras.Where(camera => camera.Id != "cam-2s"))
        {
            Assert.False(x4.Fixed);
            Assert.True(x4.CanDrive, $"{x4.Id} should drive: " + string.Join(", ", x4.MissingMeasuredFields));
            Assert.Empty(x4.MissingMeasuredFields);
            Assert.True(x4.UsesEstimatedGeometry);
            Assert.DoesNotContain(x4.EstimatedFields, field =>
                field.Field.StartsWith("speedEstimate", StringComparison.Ordinal));

            var lens = Assert.Single(x4.EstimatedFields, field => field.Field == "zoom.hfovEstimateDegrees");
            Assert.Contains("vendor-derived", lens.Source);
            Assert.Contains("0x0000", lens.Source);

            // wideEnd is null in the committed file, so the estimate's assumed direction is marked
            // estimated too rather than treated as observed.
            var direction = Assert.Single(x4.EstimatedFields, field => field.Field == "zoom.wideEnd");
            Assert.Contains("assumed", direction.Source);
            Assert.Contains("ADR 0005", direction.Source);

            // commandToMotion is null in the committed file, so the conservative delay is marked too.
            var delay = Assert.Single(x4.EstimatedFields, field => field.Field == "latencyMs.commandToMotion");
            Assert.Contains("ADR 0005", delay.Source);

            Assert.Equal(60, x4.Zoom.HfovDegrees[0].Hfov);
            Assert.Equal(3.5, x4.Zoom.HfovDegrees[^1].Hfov);
            Assert.Equal("low", x4.Zoom.WideEnd);
            Assert.True(x4.Zoom.HfovIsEstimated);
            Assert.NotNull(x4.Zoom.HfovEstimateSource);
            Assert.True(x4.Speed.PanDegPerSecondWide > 0);
            Assert.Null(x4.Latency.CommandToMotion);
            Assert.True(x4.Latency.PositionPollLowerBoundMs > 0);
        }

        var maki = Assert.Single(cameras, camera => camera.Id == "cam-2s");
        Assert.True(maki.Fixed);
        Assert.False(maki.CanDrive);
        Assert.Contains("fixed", maki.DescribeReadiness());
    }

    [Fact]
    public void A_missing_measured_delay_is_recorded_as_an_estimated_horizon_and_measured_latency_clears_it()
    {
        var withoutDelay = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 58 }, { "position": 16384, "hfov": 3.175 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              },
              "latencyMs": { "commandToMotion": null, "positionPollLowerBoundMs": 140 }
            }
            """);

        var estimated = Assert.Single(CalibrationSet.Load(withoutDelay).Cameras);
        Assert.True(estimated.CanDrive);
        Assert.True(estimated.UsesEstimatedGeometry);
        var delay = Assert.Single(estimated.EstimatedFields);
        Assert.Equal("latencyMs.commandToMotion", delay.Field);
        Assert.Contains("ADR 0005", delay.Source);
        Assert.Contains("not measured", delay.Source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(estimated.MissingMeasuredFields, field => field.Contains("latency", StringComparison.Ordinal));
        Assert.True(CameraSetup.TryFromCalibration(estimated, out var setup, out var refusal), refusal);
        Assert.True(setup!.IsEstimated);
        Assert.Equal([delay], setup.EstimatedFields);

        var withDelay = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 58 }, { "position": 16384, "hfov": 3.175 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              },
              "latencyMs": { "commandToMotion": 180 }
            }
            """);

        var measured = Assert.Single(CalibrationSet.Load(withDelay).Cameras);
        Assert.False(measured.UsesEstimatedGeometry);
        Assert.Empty(measured.EstimatedFields);
        Assert.True(CameraSetup.TryFromCalibration(measured, out var measuredSetup, out var measuredRefusal), measuredRefusal);
        Assert.False(measuredSetup!.IsEstimated);
        Assert.Empty(measuredSetup.EstimatedFields);

        var staleEstimate = measured with
        {
            EstimatedFields =
            [
                new EstimatedGeometryField(
                    "latencyMs.commandToMotion",
                    "stale declared estimate"),
            ],
        };
        Assert.True(
            CameraSetup.TryFromCalibration(staleEstimate, out var clearedSetup, out var clearedRefusal),
            clearedRefusal);
        Assert.False(clearedSetup!.IsEstimated);
        Assert.Empty(clearedSetup.EstimatedFields);
    }

    [Fact]
    public void A_measured_HFOV_table_wins_over_the_declared_estimate_without_a_code_change()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 58 }, { "position": 16384, "hfov": 3.175 } ],
                "hfovEstimateDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ],
                "hfovEstimateSource": "vendor-derived"
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "assumed conservative cap"
              },
              "latencyMs": { "commandToMotion": 180 }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.Equal(58, camera.Zoom.HfovDegrees[0].Hfov);
        Assert.Equal(3.175, camera.Zoom.HfovDegrees[^1].Hfov);
        Assert.False(camera.Zoom.HfovIsEstimated);
        Assert.Equal(14, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(12, camera.Speed.PanDegPerSecondTele);
        Assert.False(camera.UsesEstimatedGeometry);
        Assert.Empty(camera.EstimatedFields);
        Assert.True(camera.CanDrive);
    }

    [Fact]
    public void A_declared_curve_is_used_only_when_the_measured_table_is_empty_and_records_its_source()
    {
        const string curveSource = "vendor-derived curve fixture; 0x0000 assumed wide";
        var path = WriteCameras($$"""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": null,
                "hfovDegrees": [],
                "hfovEstimateDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ],
                "hfovEstimateSource": "{{curveSource}}"
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.True(camera.CanDrive);
        Assert.True(camera.UsesEstimatedGeometry);
        Assert.True(camera.Zoom.HfovIsEstimated);
        Assert.Equal(60, camera.Zoom.HfovDegrees[0].Hfov);
        Assert.Equal("low", camera.Zoom.WideEnd);
        Assert.Equal(curveSource, camera.Zoom.HfovEstimateSource);

        var curve = Assert.Single(camera.EstimatedFields, field => field.Field == "zoom.hfovEstimateDegrees");
        Assert.Equal(curveSource, curve.Source);
        var direction = Assert.Single(camera.EstimatedFields, field => field.Field == "zoom.wideEnd");
        Assert.Contains("ADR 0005", direction.Source);
        Assert.Contains("not observed", direction.Source);
    }

    [Fact]
    public void Measured_speed_wins_over_the_estimate_and_an_estimate_marks_the_field_with_its_source()
    {
        const string speedSource = "assumed conservative cap fixture; not measured (ADR 0005)";
        var path = WriteCameras($$"""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": null, "panDegPerSecondTele": null,
                "tiltDegPerSecondWide": null, "tiltDegPerSecondTele": null
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "{{speedSource}}"
              }
            }
            """);

        var estimated = Assert.Single(CalibrationSet.Load(path).Cameras);
        Assert.True(estimated.CanDrive);
        Assert.Equal(15, estimated.Speed.PanDegPerSecondWide);
        Assert.Equal(15, estimated.Speed.TiltDegPerSecondTele);
        Assert.True(estimated.UsesEstimatedGeometry);
        var speedFields = estimated.EstimatedFields
            .Where(item => item.Field.StartsWith("speedEstimate.", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(
            [
                "speedEstimate.panDegPerSecondTele",
                "speedEstimate.panDegPerSecondWide",
                "speedEstimate.tiltDegPerSecondTele",
                "speedEstimate.tiltDegPerSecondWide",
            ],
            speedFields.Select(item => item.Field).OrderBy(field => field, StringComparer.Ordinal).ToArray());
        Assert.All(speedFields, field => Assert.Equal(speedSource, field.Source));

        var measuredPath = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14.2, "panDegPerSecondTele": 14.0,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 12.0
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "assumed conservative cap"
              },
              "latencyMs": { "commandToMotion": 180 }
            }
            """);

        var measured = Assert.Single(CalibrationSet.Load(measuredPath).Cameras);
        Assert.Equal(14.2, measured.Speed.PanDegPerSecondWide);
        Assert.Equal(12.0, measured.Speed.TiltDegPerSecondTele);
        Assert.False(measured.UsesEstimatedGeometry);
        Assert.DoesNotContain(measured.EstimatedFields, item =>
            item.Field.StartsWith("speedEstimate", StringComparison.Ordinal));
    }

    [Fact]
    public void Partial_measured_speed_wins_per_field_and_only_missing_fields_use_the_declared_estimate()
    {
        const string speedSource = "assumed conservative cap fixture; not measured (ADR 0005)";
        var path = WriteCameras($$"""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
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
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.True(camera.CanDrive);
        Assert.Equal(14.2, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(15, camera.Speed.PanDegPerSecondTele);
        Assert.Equal(12.2, camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(15, camera.Speed.TiltDegPerSecondTele);
        Assert.True(camera.UsesEstimatedGeometry);

        var estimated = camera.EstimatedFields
            .Where(field => field.Field.StartsWith("speedEstimate.", StringComparison.Ordinal))
            .Select(field => field.Field)
            .OrderBy(field => field, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["speedEstimate.panDegPerSecondTele", "speedEstimate.tiltDegPerSecondTele"],
            estimated);
        Assert.DoesNotContain(camera.EstimatedFields, field => field.Field.EndsWith(".panDegPerSecondWide", StringComparison.Ordinal));
        Assert.DoesNotContain(camera.EstimatedFields, field => field.Field.EndsWith(".tiltDegPerSecondWide", StringComparison.Ordinal));
        Assert.All(
            camera.EstimatedFields.Where(field => field.Field.StartsWith("speedEstimate.", StringComparison.Ordinal)),
            field => Assert.Equal(speedSource, field.Source));
    }

    [Fact]
    public void Partial_measured_speed_without_an_estimate_refuses_and_names_the_missing_measured_field()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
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
                "tiltDegPerSecondWide": null, "tiltDegPerSecondTele": 11
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": null, "tiltDegPerSecondTele": 15,
                "source": "assumed conservative cap fixture"
              }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.False(camera.CanDrive);
        Assert.Equal(14.2, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(15, camera.Speed.PanDegPerSecondTele);
        Assert.Null(camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(11, camera.Speed.TiltDegPerSecondTele);
        Assert.Equal(["speed.tiltDegPerSecondWide"], camera.MissingMeasuredFields);
        Assert.True(camera.UsesEstimatedGeometry);
        var field = Assert.Single(
            camera.EstimatedFields,
            item => item.Field.StartsWith("speedEstimate.", StringComparison.Ordinal));
        Assert.Equal("speedEstimate.panDegPerSecondTele", field.Field);
        Assert.Contains("speed.tiltDegPerSecondWide", camera.DescribeReadiness());
    }

    [Fact]
    public void Non_positive_measured_speed_uses_a_positive_declared_estimate()
    {
        const string speedSource = "assumed conservative cap fixture; not measured";
        var path = WriteCameras($$"""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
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
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.True(camera.CanDrive);
        Assert.Equal(15, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(15, camera.Speed.PanDegPerSecondTele);
        Assert.Equal(12.2, camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(11, camera.Speed.TiltDegPerSecondTele);
        Assert.True(camera.UsesEstimatedGeometry);
        Assert.Equal(
            ["speedEstimate.panDegPerSecondTele", "speedEstimate.panDegPerSecondWide"],
            camera.EstimatedFields
                .Where(field => field.Field.StartsWith("speedEstimate.", StringComparison.Ordinal))
                .Select(field => field.Field)
                .OrderBy(field => field, StringComparer.Ordinal)
                .ToArray());
        Assert.All(
            camera.EstimatedFields.Where(field => field.Field.StartsWith("speedEstimate.", StringComparison.Ordinal)),
            field => Assert.Equal(speedSource, field.Source));
    }

    [Fact]
    public void Zero_or_negative_measured_speed_with_no_estimate_is_kept_and_refused_by_the_drive_gate()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 0, "panDegPerSecondTele": -2,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 11
              },
              "speedEstimate": null,
              "latencyMs": { "commandToMotion": 180 }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.Equal(0, camera.Speed.PanDegPerSecondWide);
        Assert.Equal(-2, camera.Speed.PanDegPerSecondTele);
        Assert.Equal(12.2, camera.Speed.TiltDegPerSecondWide);
        Assert.Equal(11, camera.Speed.TiltDegPerSecondTele);
        Assert.False(camera.CanDrive);
        Assert.Equal(
            ["speed.panDegPerSecondWide", "speed.panDegPerSecondTele"],
            camera.MissingMeasuredFields);
        Assert.False(camera.UsesEstimatedGeometry);
        Assert.Empty(camera.EstimatedFields);
    }

    [Fact]
    public void An_incomplete_measured_HFOV_table_still_wins_over_the_estimate_and_is_refused()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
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
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.Single(camera.Zoom.HfovDegrees);
        Assert.False(camera.Zoom.HfovIsEstimated);
        Assert.False(camera.CanDrive);
        Assert.Contains("zoom.hfovDegrees", camera.MissingMeasuredFields);
    }

    [Fact]
    public void A_measured_lens_without_an_observed_wide_end_is_refused_and_names_it()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": null,
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);

        Assert.False(camera.CanDrive);
        Assert.Contains("zoom.wideEnd", camera.MissingMeasuredFields);
        Assert.False(camera.Zoom.IsDirectionKnown);
    }

    [Fact]
    public void Removing_or_nulling_any_required_field_from_the_committed_X4_refuses_and_names_it()
    {
        var original = JsonNode.Parse(File.ReadAllText(RepoFile()))!;

        void CheckRefusal(Action<JsonObject> mutate, params string[] expectedFields)
        {
            var root = JsonNode.Parse(original.ToJsonString())!;
            var cameras = (JsonArray)root["cameras"]!;
            var camera = (JsonObject)cameras.First(item =>
                string.Equals((string?)item!["id"], "cam-1", StringComparison.Ordinal))!;
            mutate(camera);

            var path = WriteFile(root.ToJsonString());
            var loaded = Assert.Single(CalibrationSet.Load(path).Cameras, item => item.Id == "cam-1");

            Assert.False(loaded.CanDrive, $"expected refusal after mutating {string.Join(",", expectedFields)}");
            foreach (var field in expectedFields)
            {
                Assert.Contains(field, loaded.MissingMeasuredFields);
                Assert.Contains(field, loaded.DescribeReadiness());
            }
        }

        CheckRefusal(camera => ((JsonObject)camera["mount"]!)["positionSpace"] = null, "mount.positionSpace");
        CheckRefusal(camera => ((JsonObject)camera["mount"]!)["inverted"] = null, "mount.inverted");
        CheckRefusal(camera => ((JsonObject)camera["mount"]!)["homePanCounts"] = null, "mount.homePanCounts");
        CheckRefusal(camera => ((JsonObject)camera["mount"]!)["homeTiltCounts"] = null, "mount.homeTiltCounts");
        CheckRefusal(camera => ((JsonObject)camera["pan"]!)["countsPerDegree"] = null, "pan.countsPerDegree");
        CheckRefusal(camera => ((JsonObject)camera["pan"]!)["minCounts"] = null, "pan.minCounts", "pan.travel");
        CheckRefusal(camera => ((JsonObject)camera["pan"]!)["maxCounts"] = null, "pan.maxCounts", "pan.travel");
        CheckRefusal(camera => ((JsonObject)camera["pan"]!)["minCounts"] = 2448, "pan.travel");
        CheckRefusal(camera => ((JsonObject)camera["tilt"]!)["countsPerDegree"] = null, "tilt.countsPerDegree");
        CheckRefusal(camera => ((JsonObject)camera["tilt"]!)["minCounts"] = null, "tilt.minCounts", "tilt.travel");
        CheckRefusal(camera => ((JsonObject)camera["tilt"]!)["maxCounts"] = null, "tilt.maxCounts", "tilt.travel");
        CheckRefusal(camera => ((JsonObject)camera["zoom"]!)["maxPosition"] = null, "zoom.maxPosition");
        CheckRefusal(
            camera => ((JsonObject)camera["zoom"]!)["hfovEstimateDegrees"] = new JsonArray(),
            "zoom.hfovDegrees");
        CheckRefusal(
            camera =>
            {
                ((JsonObject)camera["speed"]!)["panDegPerSecondWide"] = null;
                ((JsonObject)camera["speed"]!)["panDegPerSecondTele"] = null;
                ((JsonObject)camera["speed"]!)["tiltDegPerSecondWide"] = null;
                ((JsonObject)camera["speed"]!)["tiltDegPerSecondTele"] = null;
                camera["speedEstimate"] = null;
            },
            "speed.panDegPerSecondWide",
            "speed.panDegPerSecondTele",
            "speed.tiltDegPerSecondWide",
            "speed.tiltDegPerSecondTele");
    }

    [Fact]
    public void Measured_lens_and_measured_speed_each_clear_only_their_own_estimate()
    {
        var measuredLens = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 58 }, { "position": 16384, "hfov": 3.175 } ],
                "hfovEstimateDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": null,
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "assumed conservative cap"
              }
            }
            """);
        var lensIsMeasured = Assert.Single(CalibrationSet.Load(measuredLens).Cameras);
        Assert.True(lensIsMeasured.CanDrive);
        Assert.False(lensIsMeasured.Zoom.HfovIsEstimated);
        Assert.True(lensIsMeasured.UsesEstimatedGeometry);
        Assert.DoesNotContain(lensIsMeasured.EstimatedFields, field => field.Field == "zoom.hfovEstimateDegrees");
        Assert.Contains(lensIsMeasured.EstimatedFields, field =>
            field.Field.StartsWith("speedEstimate.", StringComparison.Ordinal));

        var measuredSpeed = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [],
                "hfovEstimateDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ],
                "hfovEstimateSource": "vendor-derived"
              },
              "speed": {
                "panDegPerSecondWide": 14.2, "panDegPerSecondTele": 14.0,
                "tiltDegPerSecondWide": 12.2, "tiltDegPerSecondTele": 12.0
              },
              "speedEstimate": {
                "panDegPerSecondWide": 15, "panDegPerSecondTele": 15,
                "tiltDegPerSecondWide": 15, "tiltDegPerSecondTele": 15,
                "source": "assumed conservative cap"
              }
            }
            """);
        var speedIsMeasured = Assert.Single(CalibrationSet.Load(measuredSpeed).Cameras);
        Assert.True(speedIsMeasured.CanDrive);
        Assert.True(speedIsMeasured.UsesEstimatedGeometry);
        Assert.True(speedIsMeasured.Zoom.HfovIsEstimated);
        Assert.Contains(speedIsMeasured.EstimatedFields, field => field.Field == "zoom.hfovEstimateDegrees");
        Assert.DoesNotContain(speedIsMeasured.EstimatedFields, field =>
            field.Field.StartsWith("speedEstimate", StringComparison.Ordinal));
    }

    [Fact]
    public void A_hand_built_camera_is_judged_on_its_values_not_on_an_empty_list()
    {
        Assert.True(CompleteCamera().CanDrive);

        var missingHome = CompleteCamera() with
        {
            Mount = CompleteCamera().Mount with { HomePanCounts = null, HomeTiltCounts = null },
        };
        Assert.Contains("mount.homePanCounts", missingHome.MissingMeasuredFields);
        Assert.Contains("mount.homeTiltCounts", missingHome.MissingMeasuredFields);
        Assert.False(missingHome.CanDrive);

        var missingInversion = CompleteCamera() with
        {
            Mount = CompleteCamera().Mount with { Inverted = null },
        };
        Assert.Contains("mount.inverted", missingInversion.MissingMeasuredFields);
        Assert.False(missingInversion.CanDrive);

        var collapsed = CompleteCamera() with
        {
            Pan = CompleteCamera().Pan with { MinCounts = 1000, MaxCounts = 1000 },
        };
        Assert.Contains("pan.travel", collapsed.MissingMeasuredFields);
        Assert.False(collapsed.CanDrive);

        var reversed = CompleteCamera() with
        {
            Pan = CompleteCamera().Pan with { MinCounts = 1000, MaxCounts = -1000 },
        };
        Assert.Contains("pan.travel", reversed.MissingMeasuredFields);
        Assert.False(reversed.CanDrive);

        var tooWideZoom = CompleteCamera() with
        {
            Zoom = CompleteCamera().Zoom with { MaxPosition = 0xFFFF },
        };
        Assert.Contains("zoom.maxPosition", tooWideZoom.MissingMeasuredFields);
        Assert.False(tooWideZoom.CanDrive);

        var unknownDirection = CompleteCamera() with
        {
            Zoom = CompleteCamera().Zoom with { WideEnd = null },
        };
        Assert.Contains("zoom.wideEnd", unknownDirection.MissingMeasuredFields);
        Assert.False(unknownDirection.CanDrive);

        var unknownSpace = CompleteCamera() with
        {
            Mount = CompleteCamera().Mount with { PositionSpace = null },
        };
        Assert.Contains("mount.positionSpace", unknownSpace.MissingMeasuredFields);
        Assert.False(unknownSpace.CanDrive);

        var zeroScale = CompleteCamera() with
        {
            Pan = CompleteCamera().Pan with { CountsPerDegree = 0 },
        };
        Assert.Contains("pan.countsPerDegree", zeroScale.MissingMeasuredFields);
        Assert.False(zeroScale.CanDrive);

        var fixedCamera = CompleteCamera() with { Fixed = true };
        Assert.False(fixedCamera.CanDrive);
        Assert.Contains("fixed", fixedCamera.DescribeReadiness());
    }

    [Fact]
    public void The_position_poll_lower_bound_is_never_substituted_for_command_to_motion()
    {
        var path = WriteCameras("""
            {
              "id": "cam-1",
              "model": "BirdDog X4 Ultra",
              "mount": {
                "inverted": false, "positionSpace": "signed",
                "homePanCounts": 0, "homeTiltCounts": 0
              },
              "pan": { "countsPerDegree": 14.4, "minCounts": -2448, "maxCounts": 2448 },
              "tilt": { "countsPerDegree": 14.4, "minCounts": -432, "maxCounts": 1296 },
              "zoom": {
                "maxPosition": 16384, "wideEnd": "low",
                "hfovDegrees": [ { "position": 0, "hfov": 60 }, { "position": 16384, "hfov": 3.5 } ]
              },
              "speed": {
                "panDegPerSecondWide": 14, "panDegPerSecondTele": 12,
                "tiltDegPerSecondWide": 12, "tiltDegPerSecondTele": 11
              },
              "latencyMs": {
                "commandToMotion": null, "positionPollLowerBoundMs": 140.3982,
                "absolutePositionAccuracyCounts": 0
              }
            }
            """);

        var camera = Assert.Single(CalibrationSet.Load(path).Cameras);
        Assert.True(camera.CanDrive);
        Assert.Null(camera.Latency.CommandToMotion);
        Assert.Equal(140.3982, camera.Latency.PositionPollLowerBoundMs);

        Assert.True(CameraSetup.TryFromCalibration(camera, out var setup, out var refusal), refusal);
        Assert.Null(setup.CommandToMotion);
    }

    [Fact]
    public void Discovery_walks_up_to_the_calibration_file()
    {
        var calibrationDirectory = Path.Combine(_dir, "calibration");
        Directory.CreateDirectory(calibrationDirectory);
        File.WriteAllText(
            Path.Combine(calibrationDirectory, "cameras.json"),
            """{ "cameras": [ { "id": "cam-9" } ] }""");

        var nested = Path.Combine(_dir, "src", "bin");
        Directory.CreateDirectory(nested);

        var set = CalibrationSet.Discover(nested);

        Assert.Equal(CalibrationSource.File, set.Source);
        Assert.Equal("cam-9", set.Cameras[0].Id);
    }

    [Fact]
    public void A_malformed_file_throws_rather_than_silently_producing_placeholders()
    {
        var path = WriteFile("{ not valid json");

        Assert.ThrowsAny<JsonException>(() => CalibrationSet.Load(path));
    }

    private static CameraCalibration CompleteCamera() =>
        new(
            Id: "cam-1",
            Model: "BirdDog X4 Ultra",
            Ip: "192.168.10.183",
            Mount: new CameraMount("back left", Inverted: false, HomePanCounts: 0, HomeTiltCounts: 0)
            {
                PositionSpace = "signed",
            },
            Pan: new AxisCalibration(192.75, -2448, 2448),
            Tilt: new AxisCalibration(192.75, -432, 1296),
            Zoom: new ZoomCalibration(16384,
            [
                new HfovSample(0, 60),
                new HfovSample(16384, 3.5),
            ])
            {
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(80, 1.7, 60, 1.7),
            Latency: new LatencyCalibration(TimeSpan.FromMilliseconds(180), 2));

    private static string RepoFile()
    {
        var path = TestRepository.PathTo("calibration", "cameras.json");
        if (File.Exists(path))
            return path;

        throw new FileNotFoundException($"calibration/cameras.json not found at '{path}'.");
    }
}
