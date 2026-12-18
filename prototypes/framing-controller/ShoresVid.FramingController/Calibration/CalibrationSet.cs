using System.Text.Json;

namespace ShoresVid.FramingController.Calibration;

public enum CalibrationSource
{
    /// <summary>No calibration/cameras.json was found; every camera is the reference app's PTZOptics placeholder.</summary>
    MissingFile,

    /// <summary>A calibration file was loaded; cameras may still contain reference fallbacks per field.</summary>
    File,
}

/// <summary>
/// The calibration/cameras.json set (contract shared with the calibration ticket) or the reference
/// defaults when no file exists.
///
/// **Placeholders are for layout and offline tuning only.** Loading never invents a measurement: a
/// missing value is replaced by the PTZOptics placeholder and the camera is flagged. A declared
/// estimate (the vendor HFOV curve or a speed cap) may satisfy a drive field, but the camera is then
/// <see cref="CameraCalibration.UsesEstimatedGeometry"/> and the UI says so (ADR 0005).
/// <see cref="CameraCalibration.CanDrive"/> is false until every drive field is either measured or
/// estimated; reference placeholders never count. Any path that drives a camera must refuse those
/// cameras and say what is missing.
///
/// The DTO here is a deliberate second copy of
/// <c>tools/ShoresVid.Calibration/Calibration/CalibrationModels.cs</c> (throwaway prototypes): the two
/// must be changed together, and a test parses the committed file through both.
/// </summary>
public sealed record CalibrationSet(
    IReadOnlyList<CameraCalibration> Cameras,
    CalibrationSource Source,
    string? FilePath)
{
    public const string DefaultRelativePath = "calibration/cameras.json";

    /// <summary>
    /// PTZOptics reference-app numbers, never measurements: 14.4 counts/deg, 58 deg wide, 20x,
    /// +/-170 deg pan and -30..+90 deg tilt, and speeds that are mechanically plausible rather than
    /// measured. The BirdDog file uses its own measured scale and a declared vendor-derived curve
    /// (ADR 0005); these placeholders remain the fallback when a field is absent.
    ///
    /// The 100 ms preview latency budget is **not** in here: it is a budget estimate from
    /// docs/research/follow-perception.md, not a calibration figure, and it lives in
    /// <see cref="ControllerOptions.PreviewLatencyBudget"/>; the measured command-to-motion is added
    /// to it when this file carries one.
    /// </summary>
    public static CameraCalibration ReferenceCamera { get; } = CreateReferenceCamera();

    public static CalibrationSet ReferenceDefaults { get; } =
        new([ReferenceCamera], CalibrationSource.MissingFile, null);

    public static CalibrationSet Load(string path)
    {
        if (!File.Exists(path))
            return ReferenceDefaults with { FilePath = null };

        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<CalibrationFileDto>(stream, Json.Options);
        var dtos = file?.Cameras;

        if (dtos is null || dtos.Count == 0)
            return new CalibrationSet([ReferenceCamera], CalibrationSource.File, path);

        var cameras = dtos.Select(Merge).ToArray();
        return new CalibrationSet(cameras, CalibrationSource.File, path);
    }

    /// <summary>
    /// Finds calibration/cameras.json by walking up from <paramref name="startDirectory"/>
    /// (the repo root), so the prototype picks up the shared file when it lands.
    /// </summary>
    public static CalibrationSet Discover(string? startDirectory = null)
    {
        var dir = new DirectoryInfo(startDirectory ?? Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "calibration", "cameras.json");
            if (File.Exists(candidate)) return Load(candidate);
            dir = dir.Parent;
        }

        return ReferenceDefaults;
    }

    private static string EstimateSource(string? source, string field) =>
        string.IsNullOrWhiteSpace(source)
            ? $"declared {field} (no source recorded; not measured)"
            : source;

    private static CameraCalibration Merge(CameraDto dto)
    {
        var fallback = ReferenceCamera;
        var fallbacks = new List<string>();

        T Use<T>(T? value, T reference, string field) where T : struct
        {
            if (value is null) { fallbacks.Add(field); return reference; }
            return value.Value;
        }

        string? UseText(string? value, string? reference)
        {
            if (value is null) return reference;
            return value;
        }

        var space = dto.Mount?.PositionSpace is { Length: > 0 } declaredSpace
            ? declaredSpace
            : Fallback(fallback.Mount.PositionSpace!, "mount.positionSpace");
        var homePan = dto.Mount?.HomePanCounts
            ?? Fallback(space == "unsigned" ? 0x8000 : 0, "mount.homePanCounts");
        var homeTilt = dto.Mount?.HomeTiltCounts
            ?? Fallback(space == "unsigned" ? 0x8000 : 0, "mount.homeTiltCounts");
        var inverted = Use(dto.Mount?.Inverted, fallback.Mount.Inverted, "mount.inverted");

        T Fallback<T>(T reference, string field)
        {
            fallbacks.Add(field);
            return reference;
        }

        var pan = new AxisCalibration(
            Use(dto.Pan?.CountsPerDegree, fallback.Pan.CountsPerDegree, "pan.countsPerDegree"),
            dto.Pan?.MinCounts ?? Fallback(fallback.Pan.MinCounts!.Value, "pan.minCounts"),
            dto.Pan?.MaxCounts ?? Fallback(fallback.Pan.MaxCounts!.Value, "pan.maxCounts"));

        var tilt = new AxisCalibration(
            Use(dto.Tilt?.CountsPerDegree, fallback.Tilt.CountsPerDegree, "tilt.countsPerDegree"),
            dto.Tilt?.MinCounts ?? Fallback(fallback.Tilt.MinCounts!.Value, "tilt.minCounts"),
            dto.Tilt?.MaxCounts ?? Fallback(fallback.Tilt.MaxCounts!.Value, "tilt.maxCounts"));

        var maxZoom = Use(dto.Zoom?.MaxPosition, fallback.Zoom.MaxPosition, "zoom.maxPosition");

        var measuredSamples = Samples(dto.Zoom?.HfovDegrees);
        var estimateSamples = Samples(dto.Zoom?.HfovEstimateDegrees);
        var estimatedFields = new List<EstimatedGeometryField>();

        HfovSample[] samples;
        var hfovFromEstimate = false;
        if (measuredSamples.Length > 0)
        {
            samples = measuredSamples;
        }
        else if (estimateSamples.Length >= 2)
        {
            // A declared vendor curve, not a measurement (ADR 0005). It is usable, but the camera
            // must be flagged with its source rather than quietly treated as measured.
            samples = estimateSamples;
            hfovFromEstimate = true;
            estimatedFields.Add(new EstimatedGeometryField(
                "zoom.hfovEstimateDegrees",
                EstimateSource(dto.Zoom?.HfovEstimateSource, "zoom.hfovEstimateDegrees")));
        }
        else
        {
            fallbacks.Add("zoom.hfovDegrees");
            samples = fallback.Zoom.HfovDegrees.ToArray();
        }

        // Which end is wide is an observation (research §4.2). A placeholder may draw with the
        // reference lens's direction, but an unobserved direction is recorded as a fallback so the
        // camera cannot be driven on a guess. An estimate anchored at 0x0000 supplies its own
        // direction, which is still an assumption and is flagged.
        var wideEnd = dto.Zoom?.WideEnd;
        if (wideEnd is not ("low" or "high"))
        {
            if (hfovFromEstimate && samples.Length >= 2)
            {
                wideEnd = samples[0].Hfov >= samples[^1].Hfov ? "low" : "high";
                estimatedFields.Add(new EstimatedGeometryField(
                    "zoom.wideEnd",
                    "assumed from zoom.hfovEstimateDegrees direction because zoom.wideEnd was not observed (ADR 0005)"));
            }
            else
            {
                fallbacks.Add("zoom.wideEnd");
                wideEnd = fallback.Zoom.WideEnd;
            }
        }

        // Measured speed wins per field over the declared estimate, mirroring Core: a positive
        // measured field is not marked estimated. A null or non-positive measured value uses a
        // positive estimate; with no positive estimate the measured value is kept as-is (and the
        // drive gate refuses it). Each field that uses speedEstimate is recorded individually as
        // speedEstimate.<field> with its source.
        var measuredSpeed = dto.Speed;
        var estimatedSpeed = dto.SpeedEstimate;

        double SpeedField(
            double? measured,
            double? estimated,
            double fallbackValue,
            string field)
        {
            if (measured is > 0)
            {
                return measured.Value;
            }

            if (estimated is > 0)
            {
                var key = $"speedEstimate.{field}";
                estimatedFields.Add(new EstimatedGeometryField(
                    key,
                    EstimateSource(estimatedSpeed?.Source, key)));
                return estimated.Value;
            }

            if (measured is { } value)
            {
                return value;
            }

            return Fallback(fallbackValue, $"speed.{field}");
        }

        var speed = new SpeedCalibration(
            SpeedField(
                measuredSpeed?.PanDegPerSecondWide,
                estimatedSpeed?.PanDegPerSecondWide,
                fallback.Speed.PanDegPerSecondWide,
                "panDegPerSecondWide"),
            SpeedField(
                measuredSpeed?.PanDegPerSecondTele,
                estimatedSpeed?.PanDegPerSecondTele,
                fallback.Speed.PanDegPerSecondTele,
                "panDegPerSecondTele"),
            SpeedField(
                measuredSpeed?.TiltDegPerSecondWide,
                estimatedSpeed?.TiltDegPerSecondWide,
                fallback.Speed.TiltDegPerSecondWide,
                "tiltDegPerSecondWide"),
            SpeedField(
                measuredSpeed?.TiltDegPerSecondTele,
                estimatedSpeed?.TiltDegPerSecondTele,
                fallback.Speed.TiltDegPerSecondTele,
                "tiltDegPerSecondTele"));

        var latency = new LatencyCalibration(
            dto.LatencyMs?.CommandToMotion is { } commandToMotion
                ? TimeSpan.FromMilliseconds(commandToMotion)
                : null,
            dto.LatencyMs?.AbsolutePositionAccuracyCounts
                ?? fallback.Latency.AbsolutePositionAccuracyCounts)
        {
            PositionPollLowerBoundMs = dto.LatencyMs?.PositionPollLowerBoundMs,
        };

        return new CameraCalibration(
            Id: UseText(dto.Id, fallback.Id)!,
            Model: UseText(dto.Model, fallback.Model),
            Ip: dto.Ip,
            Mount: new CameraMount(UseText(dto.Mount?.Position, fallback.Mount.Position), inverted, homePan, homeTilt)
            {
                PositionSpace = space,
            },
            Pan: pan,
            Tilt: tilt,
            Zoom: new ZoomCalibration(maxZoom, samples)
            {
                HomePosition = dto.Zoom?.HomePosition,
                WideEnd = wideEnd,
                HfovEstimateSource = dto.Zoom?.HfovEstimateSource,
            },
            Speed: speed,
            Latency: latency,
            UsesReferenceDefaults: fallbacks.Count > 0)
        {
            Fixed = dto.Fixed ?? false,
            Status = dto.Status,
            UsesEstimatedGeometry = estimatedFields.Count > 0,
            EstimatedFields = estimatedFields,
            FallbackFields = fallbacks,
        };
    }

    private static HfovSample[] Samples(List<HfovDto>? samples) =>
        (samples ?? [])
            .Where(s => s.Position is not null && s.Hfov is not null)
            .Select(s => new HfovSample(s.Position!.Value, s.Hfov!.Value))
            .OrderBy(s => s.Position)
            .ToArray();

    private static CameraCalibration CreateReferenceCamera()
    {
        const double countsPerDegree = 14.4; // PTZOptics reference app
        const double wideHfov = 58.0;
        var teleHfov = 2 * Math.Atan(Math.Tan(wideHfov / 2 * Math.PI / 180) / 20) * 180 / Math.PI;

        return new CameraCalibration(
            Id: "reference-ptzoptics",
            Model: "PTZOptics (reference app placeholder)",
            Ip: null,
            Mount: new CameraMount(null, Inverted: false, HomePanCounts: 0, HomeTiltCounts: 0)
            {
                PositionSpace = "signed",
            },
            Pan: new AxisCalibration(countsPerDegree, -170 * countsPerDegree, 170 * countsPerDegree),
            Tilt: new AxisCalibration(countsPerDegree, -30 * countsPerDegree, 90 * countsPerDegree),
            Zoom: new ZoomCalibration(16384,
            [
                new HfovSample(0, wideHfov),
                new HfovSample(16384, teleHfov),
            ])
            {
                // Placeholder lens only: the reference app's zoom runs 0 wide to 16384 tele. A real
                // camera's direction is an observation and lives in the calibration file.
                WideEnd = "low",
            },
            Speed: new SpeedCalibration(
                PanDegPerSecondWide: 60,
                PanDegPerSecondTele: 6,
                TiltDegPerSecondWide: 40,
                TiltDegPerSecondTele: 4),
            // No latency: the only figure anyone has is the labelled budget estimate, which is not a
            // camera measurement and must not appear to be one.
            Latency: new LatencyCalibration(null, 0),
            UsesReferenceDefaults: true)
        {
            Fixed = false,
            Status = "reference",
            FallbackFields =
            [
                "mount.positionSpace", "mount.homePanCounts", "mount.homeTiltCounts", "mount.inverted",
                "pan.countsPerDegree", "pan.minCounts", "pan.maxCounts",
                "tilt.countsPerDegree", "tilt.minCounts", "tilt.maxCounts",
                "zoom.maxPosition", "zoom.hfovDegrees", "zoom.wideEnd",
                "speed.panDegPerSecondWide", "speed.panDegPerSecondTele",
                "speed.tiltDegPerSecondWide", "speed.tiltDegPerSecondTele",
            ],
        };
    }

    private sealed class CalibrationFileDto
    {
        public int? SchemaVersion { get; set; }
        public string? MeasuredAt { get; set; }
        public string? Tool { get; set; }
        public string? Notes { get; set; }
        public List<CameraDto>? Cameras { get; set; }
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
        public List<HfovDto>? HfovDegrees { get; set; }
        public List<HfovDto>? HfovEstimateDegrees { get; set; }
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
