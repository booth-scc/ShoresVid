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
/// missing value is replaced by the PTZOptics placeholder and the camera is flagged, and
/// <see cref="CameraCalibration.CanDrive"/> stays false until every measured field is present. Any
/// path that drives a camera must refuse those cameras and say what is missing.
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
    /// PTZOptics reference-app numbers. Placeholders until ticket #7 calibrates the BirdDogs:
    /// 14.4 counts/deg, 58 deg wide, 20x, +/-170 deg pan and -30..+90 deg tilt, and speeds that
    /// are mechanically plausible rather than measured (the controller never relied on them).
    ///
    /// The 110 ms prediction horizon is **not** in here: it is a budget estimate from
    /// docs/research/follow-perception.md, not a calibration figure, and it lives in
    /// <see cref="ControllerOptions.DefaultPredictionHorizon"/>.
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

    private static CameraCalibration Merge(CameraDto dto)
    {
        var fallback = ReferenceCamera;
        var usedFallback = false;

        T Use<T>(T? value, T reference) where T : struct
        {
            if (value is null) { usedFallback = true; return reference; }
            return value.Value;
        }

        string? UseText(string? value, string? reference)
        {
            if (value is null) { usedFallback = true; return reference; }
            return value;
        }

        var homePan = Use(dto.Mount?.HomePanCounts, fallback.Mount.HomePanCounts);
        var homeTilt = Use(dto.Mount?.HomeTiltCounts, fallback.Mount.HomeTiltCounts);
        var inverted = Use(dto.Mount?.Inverted, fallback.Mount.Inverted);

        var pan = new AxisCalibration(
            Use(dto.Pan?.CountsPerDegree, fallback.Pan.CountsPerDegree),
            Use(dto.Pan?.MinCounts, fallback.Pan.MinCounts),
            Use(dto.Pan?.MaxCounts, fallback.Pan.MaxCounts));

        var tilt = new AxisCalibration(
            Use(dto.Tilt?.CountsPerDegree, fallback.Tilt.CountsPerDegree),
            Use(dto.Tilt?.MinCounts, fallback.Tilt.MinCounts),
            Use(dto.Tilt?.MaxCounts, fallback.Tilt.MaxCounts));

        var maxZoom = Use(dto.Zoom?.MaxPosition, fallback.Zoom.MaxPosition);

        var samples = (dto.Zoom?.HfovDegrees ?? [])
            .Where(s => s.Position is not null && s.Hfov is not null)
            .Select(s => new HfovSample(s.Position!.Value, s.Hfov!.Value))
            .OrderBy(s => s.Position)
            .ToArray();
        if (samples.Length < 2)
        {
            usedFallback = true;
            samples = fallback.Zoom.HfovDegrees.ToArray();
        }

        var speed = new SpeedCalibration(
            Use(dto.Speed?.PanDegPerSecondWide, fallback.Speed.PanDegPerSecondWide),
            Use(dto.Speed?.PanDegPerSecondTele, fallback.Speed.PanDegPerSecondTele),
            Use(dto.Speed?.TiltDegPerSecondWide, fallback.Speed.TiltDegPerSecondWide),
            Use(dto.Speed?.TiltDegPerSecondTele, fallback.Speed.TiltDegPerSecondTele));

        var latency = new LatencyCalibration(
            dto.LatencyMs?.CommandToMotion is { } commandToMotion
                ? TimeSpan.FromMilliseconds(commandToMotion)
                : null,
            Use(dto.LatencyMs?.AbsolutePositionAccuracyCounts, fallback.Latency.AbsolutePositionAccuracyCounts))
        {
            PositionPollLowerBoundMs = dto.LatencyMs?.PositionPollLowerBoundMs,
        };

        return new CameraCalibration(
            Id: UseText(dto.Id, fallback.Id)!,
            Model: UseText(dto.Model, fallback.Model),
            Ip: dto.Ip,
            Mount: new CameraMount(UseText(dto.Mount?.Position, fallback.Mount.Position), inverted, homePan, homeTilt)
            {
                PositionSpace = dto.Mount?.PositionSpace,
            },
            Pan: pan,
            Tilt: tilt,
            Zoom: new ZoomCalibration(maxZoom, samples)
            {
                HomePosition = dto.Zoom?.HomePosition,
                WideEnd = dto.Zoom?.WideEnd,
            },
            Speed: speed,
            Latency: latency,
            UsesReferenceDefaults: usedFallback)
        {
            Fixed = dto.Fixed ?? false,
            Status = dto.Status,
            MissingMeasuredFields = Missing(dto),
        };
    }

    /// <summary>
    /// The measured fields a drive path needs. Deliberately computed from the file, not from
    /// <c>UsesReferenceDefaults</c>: provenance fields falling back must not block driving, while a
    /// missing counts-per-degree must.
    /// </summary>
    private static IReadOnlyList<string> Missing(CameraDto dto)
    {
        var missing = new List<string>();

        void Need(bool present, string name)
        {
            if (!present) missing.Add(name);
        }

        Need(dto.Pan?.CountsPerDegree is not null, "pan.countsPerDegree");
        Need(dto.Pan?.MinCounts is not null, "pan.minCounts");
        Need(dto.Pan?.MaxCounts is not null, "pan.maxCounts");
        Need(dto.Tilt?.CountsPerDegree is not null, "tilt.countsPerDegree");
        Need(dto.Tilt?.MinCounts is not null, "tilt.minCounts");
        Need(dto.Tilt?.MaxCounts is not null, "tilt.maxCounts");
        Need(dto.Zoom?.MaxPosition is not null, "zoom.maxPosition");
        Need((dto.Zoom?.HfovDegrees?.Count ?? 0) >= 2, "zoom.hfovDegrees");
        Need(dto.Speed?.PanDegPerSecondWide is not null, "speed.panDegPerSecondWide");
        Need(dto.Speed?.PanDegPerSecondTele is not null, "speed.panDegPerSecondTele");
        Need(dto.Speed?.TiltDegPerSecondWide is not null, "speed.tiltDegPerSecondWide");
        Need(dto.Speed?.TiltDegPerSecondTele is not null, "speed.tiltDegPerSecondTele");
        Need(dto.Mount?.Inverted is not null, "mount.inverted");

        return missing;
    }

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
            ]),
            Speed: new SpeedCalibration(
                PanDegPerSecondWide: 60,
                PanDegPerSecondTele: 6,
                TiltDegPerSecondWide: 40,
                TiltDegPerSecondTele: 4),
            // No latency: the only figure anyone has is the labelled 110 ms budget estimate, which is
            // not a camera measurement and must not appear to be one.
            Latency: new LatencyCalibration(null, 0),
            UsesReferenceDefaults: true)
        {
            Fixed = false,
            Status = "reference",
            MissingMeasuredFields = ["reference placeholder: nothing about this camera is measured"],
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
