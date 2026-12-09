using ShoresVid.Calibration.Calibration;
using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Tests;

/// <summary>
/// `calibration/cameras.json` is read by two hand-maintained DTOs: the tool's
/// <see cref="CalibrationStore"/> and the prototype's <see cref="CalibrationSet"/>. That duplication
/// is deliberate for throwaway prototypes, and it is exactly why it needs a test: a key added to one
/// copy and not the other is invisible until a field silently reads as null.
///
/// Both are pointed at the committed file. No camera is involved.
/// </summary>
public class CommittedCalibrationCrossSchemaTests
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
    public void Every_key_the_prototype_reads_is_present_in_the_file_the_tool_writes()
    {
        var path = RepoFile();
        var toolCameras = CalibrationStore.Load(path).Cameras;

        foreach (var toolCamera in toolCameras)
        {
            // Re-serializing with the tool's DTO and re-reading with the prototype's proves the key
            // names agree: a renamed key would come back as the merged placeholder instead.
            var roundTrip = Path.Combine(
                Path.GetTempPath(), "calibration-roundtrip-" + Guid.NewGuid().ToString("n") + ".json");
            try
            {
                CalibrationStore.Save(roundTrip, new CalibrationFile { Cameras = [toolCamera] });
                var prototypeCamera = Assert.Single(CalibrationSet.Load(roundTrip).Cameras);
                var reference = CalibrationSet.ReferenceCamera;

                Assert.Equal(toolCamera.Id, prototypeCamera.Id);
                Assert.Equal(toolCamera.Ip, prototypeCamera.Ip);
                Assert.Equal(toolCamera.Fixed, prototypeCamera.Fixed);
                Assert.Equal(toolCamera.Status, prototypeCamera.Status);
                Assert.Equal(
                    toolCamera.Mount.Inverted ?? reference.Mount.Inverted,
                    prototypeCamera.Mount.Inverted);
                Assert.Equal(
                    toolCamera.Mount.PositionSpace ?? reference.Mount.PositionSpace,
                    prototypeCamera.Mount.PositionSpace);
                Assert.Equal(
                    toolCamera.Mount.HomePanCounts ?? reference.Mount.HomePanCounts,
                    prototypeCamera.Mount.HomePanCounts);
                Assert.Equal(
                    toolCamera.Mount.HomeTiltCounts ?? reference.Mount.HomeTiltCounts,
                    prototypeCamera.Mount.HomeTiltCounts);
                Assert.Equal(
                    toolCamera.Pan.CountsPerDegree ?? reference.Pan.CountsPerDegree,
                    prototypeCamera.Pan.CountsPerDegree);
                Assert.Equal(
                    toolCamera.Pan.MinCounts ?? reference.Pan.MinCounts,
                    prototypeCamera.Pan.MinCounts);
                Assert.Equal(
                    toolCamera.Tilt.CountsPerDegree ?? reference.Tilt.CountsPerDegree,
                    prototypeCamera.Tilt.CountsPerDegree);
                Assert.Equal(
                    toolCamera.Zoom.MaxPosition ?? reference.Zoom.MaxPosition,
                    prototypeCamera.Zoom.MaxPosition, 6);
                Assert.Equal(toolCamera.Zoom.HomePosition, prototypeCamera.Zoom.HomePosition);
                Assert.Equal(
                    toolCamera.Zoom.WideEnd ?? reference.Zoom.WideEnd,
                    prototypeCamera.Zoom.WideEnd);
                Assert.Equal(
                    toolCamera.Zoom.HfovDegrees.Count == 0
                        ? reference.Zoom.HfovDegrees.Count
                        : toolCamera.Zoom.HfovDegrees.Count,
                    prototypeCamera.Zoom.HfovDegrees.Count);
                Assert.Equal(
                    toolCamera.Speed.PanDegPerSecondWide ?? reference.Speed.PanDegPerSecondWide,
                    prototypeCamera.Speed.PanDegPerSecondWide);
                Assert.Equal(
                    toolCamera.LatencyMs.AbsolutePositionAccuracyCounts
                        ?? reference.Latency.AbsolutePositionAccuracyCounts,
                    prototypeCamera.Latency.AbsolutePositionAccuracyCounts);
                Assert.Equal(
                    toolCamera.LatencyMs.PositionPollLowerBoundMs,
                    prototypeCamera.Latency.PositionPollLowerBoundMs);
                Assert.Equal(
                    toolCamera.LatencyMs.CommandToMotion,
                    prototypeCamera.Latency.CommandToMotion?.TotalMilliseconds);
            }
            finally
            {
                File.Delete(roundTrip);
            }
        }
    }

    [Fact]
    public void No_camera_in_the_committed_file_is_drivable_because_nothing_is_measured_yet()
    {
        var path = RepoFile();

        foreach (var camera in CalibrationSet.Load(path).Cameras)
        {
            Assert.False(camera.CanDrive, $"{camera.Id} should not be drivable");
            Assert.NotEmpty(camera.MissingMeasuredFields);
        }
    }
}
