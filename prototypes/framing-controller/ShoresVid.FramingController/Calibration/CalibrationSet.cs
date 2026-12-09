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
/// The calibration/cameras.json set (contract shared with the calibration ticket) or the
/// reference defaults when no file exists. Loading never invents a measurement: a missing
/// value is replaced by the PTZOptics placeholder and the camera is flagged.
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
            TimeSpan.FromMilliseconds(Use(dto.LatencyMs?.CommandToMotion, fallback.Latency.CommandToMotion.TotalMilliseconds)),
            Use(dto.LatencyMs?.AbsolutePositionAccuracyCounts, fallback.Latency.AbsolutePositionAccuracyCounts));

        return new CameraCalibration(
            Id: UseText(dto.Id, fallback.Id)!,
            Model: UseText(dto.Model, fallback.Model),
            Ip: dto.Ip,
            Mount: new CameraMount(UseText(dto.Mount?.Position, fallback.Mount.Position), inverted, homePan, homeTilt),
            Pan: pan,
            Tilt: tilt,
            Zoom: new ZoomCalibration(maxZoom, samples),
            Speed: speed,
            Latency: latency,
            UsesReferenceDefaults: usedFallback)
        {
            Fixed = dto.Fixed ?? false,
            Status = dto.Status,
        };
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
            Mount: new CameraMount(null, Inverted: false, HomePanCounts: 0, HomeTiltCounts: 0),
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
            Latency: new LatencyCalibration(TimeSpan.FromMilliseconds(110), 0),
            UsesReferenceDefaults: true)
        {
            Fixed = false,
            Status = "reference",
        };
    }

    private sealed class CalibrationFileDto
    {
        public List<CameraDto>? Cameras { get; set; }
    }

    private sealed class CameraDto
    {
        public string? Id { get; set; }
        public string? Model { get; set; }
        public string? Ip { get; set; }
        public bool? Fixed { get; set; }
        public string? Status { get; set; }
        public MountDto? Mount { get; set; }
        public AxisDto? Pan { get; set; }
        public AxisDto? Tilt { get; set; }
        public ZoomDto? Zoom { get; set; }
        public SpeedDto? Speed { get; set; }
        public LatencyDto? LatencyMs { get; set; }
    }

    private sealed class MountDto
    {
        public string? Position { get; set; }
        public bool? Inverted { get; set; }
        public int? HomePanCounts { get; set; }
        public int? HomeTiltCounts { get; set; }
    }

    private sealed class AxisDto
    {
        public double? CountsPerDegree { get; set; }
        public double? MinCounts { get; set; }
        public double? MaxCounts { get; set; }
    }

    private sealed class ZoomDto
    {
        public double? MaxPosition { get; set; }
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
    }

    private sealed class LatencyDto
    {
        public double? CommandToMotion { get; set; }
        public double? AbsolutePositionAccuracyCounts { get; set; }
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
