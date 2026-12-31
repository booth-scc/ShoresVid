using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace ShoresVid.Core.Follow;

public enum CalibrationSource
{
    /// <summary>No calibration file existed at the path; there are no cameras and no placeholders.</summary>
    MissingFile,

    /// <summary>A calibration file was loaded; individual measurements may still be null.</summary>
    File,
}

/// <summary>
/// The per-Camera calibration file named by <c>calibrationFile</c> (the shared contract in
/// <c>calibration/schema.md</c>).
///
/// **The production loader never substitutes reference defaults.** A null in the file stays missing
/// and the Follow drive gate names it. A declared estimate (ADR 0005's vendor HFOV curve or a speed
/// cap) may be used in place of a measurement, but then the camera is flagged
/// <see cref="CameraCalibration.UsesEstimatedGeometry"/> with its fields and sources recorded.
///
/// A malformed file throws rather than silently producing placeholders.
/// </summary>
public sealed record CalibrationSet(
    IReadOnlyList<CameraCalibration> Cameras,
    CalibrationSource Source,
    string? FilePath)
{
    public const string DefaultRelativePath = "calibration/cameras.json";

    public static CalibrationSet Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!File.Exists(path))
            return new CalibrationSet([], CalibrationSource.MissingFile, null);

        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<CalibrationFileDto>(stream, Json.Options);
        var dtos = file?.Cameras;

        if (dtos is null || dtos.Count == 0)
            return new CalibrationSet([], CalibrationSource.File, path);

        var cameras = dtos
            .Where(dto => dto is not null)
            .Select(dto => Merge(dto!))
            .ToArray();

        return new CalibrationSet(cameras, CalibrationSource.File, path);
    }

    /// <summary>
    /// Finds calibration/cameras.json by walking up from <paramref name="startDirectory"/>. A
    /// missing file yields an empty set, never reference placeholders.
    /// </summary>
    public static CalibrationSet Discover(string? startDirectory = null)
    {
        var directory = new DirectoryInfo(startDirectory ?? Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "calibration", "cameras.json");
            if (File.Exists(candidate))
                return Load(candidate);

            directory = directory.Parent;
        }

        return new CalibrationSet([], CalibrationSource.MissingFile, null);
    }

    public CameraCalibration? Find(string cameraId) =>
        Cameras.FirstOrDefault(camera => string.Equals(camera.Id, cameraId, StringComparison.Ordinal));

    public bool TryGetCamera(
        string cameraId,
        [NotNullWhen(true)] out CameraCalibration? camera,
        out string reason)
    {
        camera = Find(cameraId);
        if (camera is not null)
        {
            reason = string.Empty;
            return true;
        }

        reason = FilePath is null
            ? $"camera '{cameraId}' has no calibration: no calibration file was loaded."
            : $"camera '{cameraId}' is not in the calibration file '{FilePath}'.";
        return false;
    }

    private static CameraCalibration Merge(CameraDto dto)
    {
        var estimatedFields = new List<EstimatedGeometryField>();

        var positionSpace = dto.Mount?.PositionSpace is { Length: > 0 } declaredSpace
            ? declaredSpace
            : null;

        var mount = new CameraMount(
            dto.Mount?.Position,
            dto.Mount?.Inverted,
            dto.Mount?.HomePanCounts,
            dto.Mount?.HomeTiltCounts)
        {
            PositionSpace = positionSpace,
        };

        var pan = new AxisCalibration(
            dto.Pan?.CountsPerDegree,
            dto.Pan?.MinCounts,
            dto.Pan?.MaxCounts);

        var tilt = new AxisCalibration(
            dto.Tilt?.CountsPerDegree,
            dto.Tilt?.MinCounts,
            dto.Tilt?.MaxCounts);

        var measuredSamples = Samples(dto.Zoom?.HfovDegrees);
        var estimateSamples = Samples(dto.Zoom?.HfovEstimateDegrees);

        HfovSample[] samples;
        var hfovEstimated = false;
        if (measuredSamples.Length > 0)
        {
            // A measured table wins whenever it has points; a later measurement replaces the estimate
            // with no code change. If it is incomplete the drive gate refuses it rather than quietly
            // falling back to the estimate.
            samples = measuredSamples;
        }
        else if (estimateSamples.Length >= 2)
        {
            // A declared vendor curve, not a measurement (ADR 0005). Usable, but labelled.
            samples = estimateSamples;
            hfovEstimated = true;
            estimatedFields.Add(new EstimatedGeometryField(
                "zoom.hfovEstimateDegrees",
                EstimateSource(dto.Zoom?.HfovEstimateSource, "zoom.hfovEstimateDegrees")));
        }
        else
        {
            samples = [];
        }

        // Which end is wide is an observation (research §4.2). An estimate anchored at 0x0000
        // supplies its own direction, which is still an assumption and is flagged.
        var wideEnd = dto.Zoom?.WideEnd;
        if (wideEnd is not ("low" or "high"))
        {
            if (hfovEstimated && samples.Length >= 2)
            {
                wideEnd = samples[0].Hfov >= samples[^1].Hfov ? "low" : "high";
                estimatedFields.Add(new EstimatedGeometryField(
                    "zoom.wideEnd",
                    "assumed from zoom.hfovEstimateDegrees direction because zoom.wideEnd was not observed (ADR 0005)"));
            }
            else
            {
                wideEnd = null;
            }
        }

        // Measured speed wins per field over the declared estimate: a positive measured pan-wide
        // value does not force the other three fields off their declared caps. A measured value
        // that is null or non-positive is treated as absent and uses a positive estimate; with no
        // positive estimate it is kept as-is and the drive gate refuses it. Each field that does
        // use speedEstimate is recorded individually with its source.
        var measuredSpeed = dto.Speed;
        var estimateSpeed = dto.SpeedEstimate;

        double? MergeSpeed(double? measured, double? estimate, string field)
        {
            if (measured is > 0)
            {
                return measured;
            }

            if (estimate is > 0)
            {
                var key = $"speedEstimate.{field}";
                estimatedFields.Add(new EstimatedGeometryField(key, EstimateSource(estimateSpeed?.Source, key)));
                return estimate;
            }

            return measured;
        }

        var speed = new SpeedCalibration(
            MergeSpeed(measuredSpeed?.PanDegPerSecondWide, estimateSpeed?.PanDegPerSecondWide, "panDegPerSecondWide"),
            MergeSpeed(measuredSpeed?.PanDegPerSecondTele, estimateSpeed?.PanDegPerSecondTele, "panDegPerSecondTele"),
            MergeSpeed(measuredSpeed?.TiltDegPerSecondWide, estimateSpeed?.TiltDegPerSecondWide, "tiltDegPerSecondWide"),
            MergeSpeed(measuredSpeed?.TiltDegPerSecondTele, estimateSpeed?.TiltDegPerSecondTele, "tiltDegPerSecondTele"));

        var commandToMotion = dto.LatencyMs?.CommandToMotion is { } value
            ? TimeSpan.FromMilliseconds(value)
            : (TimeSpan?)null;
        var latency = new LatencyCalibration(
            commandToMotion,
            dto.LatencyMs?.AbsolutePositionAccuracyCounts)
        {
            PositionPollLowerBoundMs = dto.LatencyMs?.PositionPollLowerBoundMs,
        };

        // With no measured command-to-motion, Follow predicts on ADR 0005's conservative 250 ms
        // estimate. That is a declared estimate too, so it is recorded and labelled **estimated**;
        // a measured commandToMotion clears it.
        if (commandToMotion is null)
        {
            estimatedFields.Add(new EstimatedGeometryField(
                EstimatedFieldNames.CommandToMotion,
                ControllerOptions.ConservativeFallbackSource));
        }

        var zoom = new ZoomCalibration(dto.Zoom?.MaxPosition, samples)
        {
            HomePosition = dto.Zoom?.HomePosition,
            WideEnd = wideEnd,
            HfovEstimateSource = hfovEstimated ? dto.Zoom?.HfovEstimateSource : null,
            HfovIsEstimated = hfovEstimated,
        };

        return new CameraCalibration(
            Id: dto.Id ?? string.Empty,
            Model: dto.Model,
            Ip: dto.Ip,
            Mount: mount,
            Pan: pan,
            Tilt: tilt,
            Zoom: zoom,
            Speed: speed,
            Latency: latency)
        {
            Fixed = dto.Fixed ?? false,
            Status = dto.Status,
            UsesEstimatedGeometry = estimatedFields.Count > 0,
            EstimatedFields = estimatedFields,
        };
    }

    private static string EstimateSource(string? source, string field) =>
        string.IsNullOrWhiteSpace(source)
            ? $"declared {field} (no source recorded; not measured)"
            : source;

    private static HfovSample[] Samples(List<HfovDto?>? samples) =>
        (samples ?? [])
            .Where(sample => sample is not null && sample.Position is not null && sample.Hfov is not null)
            .Select(sample => new HfovSample(sample!.Position!.Value, sample.Hfov!.Value))
            .OrderBy(sample => sample.Position)
            .ToArray();

    private sealed class CalibrationFileDto
    {
        public int? SchemaVersion { get; set; }
        public string? MeasuredAt { get; set; }
        public string? Tool { get; set; }
        public string? Notes { get; set; }
        public List<CameraDto?>? Cameras { get; set; }
    }

    private sealed class CameraDto
    {
        public string? Id { get; set; }
        public string? Model { get; set; }
        public string? Ip { get; set; }
        public bool? Fixed { get; set; }
        public string? Status { get; set; }
        public string? Notes { get; set; }
        public MountDto? Mount { get; set; }
        public AxisDto? Pan { get; set; }
        public AxisDto? Tilt { get; set; }
        public ZoomDto? Zoom { get; set; }
        public SpeedDto? Speed { get; set; }
        public SpeedEstimateDto? SpeedEstimate { get; set; }
        public LatencyDto? LatencyMs { get; set; }
        public ReferenceDefaultsDto? ReferenceDefaults { get; set; }
    }

    private sealed class MountDto
    {
        public string? Position { get; set; }
        public bool? Inverted { get; set; }
        public string? PositionSpace { get; set; }
        public int? HomePanCounts { get; set; }
        public int? HomeTiltCounts { get; set; }
    }

    private sealed class AxisDto
    {
        public double? CountsPerDegree { get; set; }
        public double? MinCounts { get; set; }
        public double? MaxCounts { get; set; }
        public bool? LinearAtExtremes { get; set; }
        public string? Derivation { get; set; }
        public double? MaxResidualDegrees { get; set; }
        public int? Samples { get; set; }
    }

    private sealed class ZoomDto
    {
        public double? MaxPosition { get; set; }
        public int? HomePosition { get; set; }
        public string? WideEnd { get; set; }
        public List<HfovDto?>? HfovDegrees { get; set; }
        public List<HfovDto?>? HfovEstimateDegrees { get; set; }
        public string? HfovEstimateSource { get; set; }
    }

    private sealed class HfovDto
    {
        public double? Position { get; set; }
        public double? Hfov { get; set; }
    }

    private sealed class SpeedDto
    {
        public double? PanDegPerSecondWide { get; set; }
        public double? PanDegPerSecondTele { get; set; }
        public double? TiltDegPerSecondWide { get; set; }
        public double? TiltDegPerSecondTele { get; set; }
        public string? Method { get; set; }
        public int? SpeedCode { get; set; }
    }

    private sealed class SpeedEstimateDto
    {
        public double? PanDegPerSecondWide { get; set; }
        public double? PanDegPerSecondTele { get; set; }
        public double? TiltDegPerSecondWide { get; set; }
        public double? TiltDegPerSecondTele { get; set; }
        public string? Source { get; set; }
        public int? SpeedCode { get; set; }
    }

    private sealed class LatencyDto
    {
        public double? CommandToMotion { get; set; }
        public double? PositionPollLowerBoundMs { get; set; }
        public double? AbsolutePositionAccuracyCounts { get; set; }
        public double? CommandToAck { get; set; }
        public string? CommandToMotionMethod { get; set; }
        public double? PositionPollIntervalMs { get; set; }
        public double? AbsolutePositionAccuracyMeanCounts { get; set; }
        public int? AbsolutePositionAccuracySamples { get; set; }
    }

    private sealed class ReferenceDefaultsDto
    {
        public string? Note { get; set; }
        public double? PanMechanicalRangeDegrees { get; set; }
        public double? TiltMechanicalRangeDegrees { get; set; }
        public int? ZoomMaxPosition { get; set; }
        public double? HfovWideDegrees { get; set; }
        public double? HfovTeleDegrees { get; set; }
        public double? CountsPerDegreeFull16Bit { get; set; }
        public double? CountsPerDegreeSony160 { get; set; }
    }

    private static class Json
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        };
    }
}
