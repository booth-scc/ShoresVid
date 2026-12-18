using System.Text.Json;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Configuration;

/// <summary>
/// Strict config loader. It never substitutes a default for a missing required field: a file
/// that does not fully validate yields named errors and no <see cref="ShoresVidConfig"/>.
/// Unknown keys are ignored so the file can carry comments and future fields.
/// </summary>
public static class ConfigLoader
{
    public const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    public static ConfigLoadResult Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ConfigLoadResult.Failure(path, [new ConfigError(
                ConfigErrorCodes.FileUnreadable,
                $"The config path '{path}' is not a usable Windows path: {exception.Message}")]);
        }

        if (!File.Exists(fullPath))
        {
            return ConfigLoadResult.Failure(fullPath, [new ConfigError(
                ConfigErrorCodes.FileMissing,
                $"The config file '{fullPath}' does not exist. Copy docs/config/example.json to that path and edit it, or pass --config <path>.")]);
        }

        string text;
        try
        {
            text = File.ReadAllText(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ConfigLoadResult.Failure(fullPath, [new ConfigError(
                ConfigErrorCodes.FileUnreadable,
                $"The config file '{fullPath}' could not be read: {exception.Message}. Check that the file exists and this account can read it.")]);
        }

        ConfigDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ConfigDto>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            return ConfigLoadResult.Failure(fullPath, [new ConfigError(
                ConfigErrorCodes.JsonInvalid,
                $"The config file '{fullPath}' is not valid JSON: {Describe(exception)}")]);
        }

        if (dto is null)
        {
            return ConfigLoadResult.Failure(fullPath, [new ConfigError(
                ConfigErrorCodes.JsonInvalid,
                $"The config file '{fullPath}' is empty or contains only JSON null. It must contain a config object.")]);
        }

        var errors = new List<ConfigError>();
        var config = Validate(dto, fullPath, errors, out var calibrationPath);

        return config is null || errors.Count > 0
            ? ConfigLoadResult.Failure(fullPath, errors, calibrationPath)
            : ConfigLoadResult.Success(fullPath, config, calibrationPath);
    }

    private static ShoresVidConfig? Validate(
        ConfigDto dto,
        string configPath,
        List<ConfigError> errors,
        out string? calibrationPath)
    {
        calibrationPath = null;

        var schemaVersion = dto.SchemaVersion;
        if (schemaVersion is null)
        {
            Missing(errors, "schemaVersion");
        }
        else if (schemaVersion != SupportedSchemaVersion)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.SchemaVersion,
                $"schemaVersion {schemaVersion} is not supported; this build reads schemaVersion {SupportedSchemaVersion}. " +
                "Migrate the file (see docs/config/schema.md) or run a build that supports the newer version."));
        }

        var switcher = ValidateSwitcher(dto.Switcher, errors);
        var cameras = ValidateCameras(dto.Cameras, errors);
        var calibrationFile = RequiredText(dto.CalibrationFile, "calibrationFile", errors);
        var shots = ValidateShots(dto.Shots, cameras, errors);
        var previews = ValidatePreviews(dto.Previews, errors);
        var ui = ValidateUi(dto.Ui, errors);
        var logging = ValidateLogging(dto.Logging, errors);

        if (calibrationFile is not null)
        {
            calibrationPath = ResolveCalibrationPath(configPath, calibrationFile);
            ValidateCalibrationFile(calibrationPath, errors);
        }

        if (errors.Count > 0)
        {
            return null;
        }

        return new ShoresVidConfig(
            SchemaVersion: schemaVersion!.Value,
            Switcher: switcher!,
            Cameras: cameras,
            CalibrationFile: calibrationFile!,
            Shots: shots,
            Previews: previews!,
            Ui: ui!,
            Logging: logging!);
    }

    private static SwitcherConfig? ValidateSwitcher(SwitcherDto? switcher, List<ConfigError> errors)
    {
        if (switcher is null)
        {
            Missing(errors, "switcher");
            return null;
        }

        var host = RequiredText(switcher.Host, "switcher.host", errors);
        var port = switcher.Port;
        if (port is null)
        {
            Missing(errors, "switcher.port");
        }
        else if (port is < 1 or > 65535)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.SwitcherPortInvalid,
                $"switcher.port must be between 1 and 65535; found {port}. The ATEM control port is usually 9910."));
            port = null;
        }

        if (host is not null && !HostSyntax.IsValid(host))
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.SwitcherHostInvalid,
                $"switcher.host '{host}' is not an IP address or DNS name. Use the switcher's address, for example 192.168.10.159."));
            host = null;
        }

        return host is null || port is null ? null : new SwitcherConfig(host, port.Value);
    }

    private static List<CameraConfig> ValidateCameras(List<CameraDto?>? cameras, List<ConfigError> errors)
    {
        var valid = new List<CameraConfig>();

        if (cameras is null)
        {
            Missing(errors, "cameras");
            return valid;
        }

        if (cameras.Count == 0)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.FieldInvalid,
                "cameras must contain at least one camera. Copy the cameras from docs/config/example.json."));
            return valid;
        }

        for (var index = 0; index < cameras.Count; index++)
        {
            var camera = cameras[index];
            var field = $"cameras[{index}]";
            if (camera is null)
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.FieldInvalid,
                    $"{field} must be an object, not null."));
                continue;
            }

            var id = RequiredText(camera.Id, $"{field}.id", errors);
            var name = RequiredText(camera.Name, $"{field}.name", errors);
            var model = RequiredText(camera.Model, $"{field}.model", errors);
            var host = RequiredText(camera.Host, $"{field}.host", errors);
            var ndiName = RequiredText(camera.NdiName, $"{field}.ndiName", errors);
            var kind = RequiredKind(camera.Kind, field, errors);

            var switcherInput = camera.SwitcherInput;
            if (switcherInput is null)
            {
                Missing(errors, $"{field}.switcherInput");
            }
            else if (switcherInput < 1)
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.SwitcherInputInvalid,
                    $"{field}.switcherInput must be a positive ATEM input number; found {switcherInput}."));
                switcherInput = null;
            }

            if (host is not null && !HostSyntax.IsValid(host))
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.CameraHostInvalid,
                    $"{field}.host '{host}' is not an IP address or DNS name. Use the address of camera '{id ?? field}'."));
                host = null;
            }

            if (id is null || name is null || model is null || host is null || ndiName is null ||
                kind is null || switcherInput is null)
            {
                continue;
            }

            valid.Add(new CameraConfig(id, name, model, host, kind.Value, switcherInput.Value, ndiName));
        }

        AddDuplicateErrors(
            valid,
            camera => camera.Id,
            ConfigErrorCodes.CameraIdDuplicate,
            "Camera id '{0}' appears more than once. Camera ids must be unique.",
            errors);

        AddDuplicateErrors(
            valid,
            camera => camera.SwitcherInput.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ConfigErrorCodes.SwitcherInputDuplicate,
            "Switcher input {0} is assigned to more than one camera. Each camera needs its own ATEM input (see docs/companion/gaps.md G9).",
            errors);

        return valid;
    }

    private static CameraKind? RequiredKind(string? kind, string field, List<ConfigError> errors)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            Missing(errors, $"{field}.kind");
            return null;
        }

        if (kind.Equals("ptz", StringComparison.OrdinalIgnoreCase))
        {
            return CameraKind.Ptz;
        }

        if (kind.Equals("fixed", StringComparison.OrdinalIgnoreCase))
        {
            return CameraKind.Fixed;
        }

        errors.Add(new ConfigError(
            ConfigErrorCodes.CameraKindInvalid,
            $"{field}.kind must be 'ptz' or 'fixed'; found '{kind}'."));
        return null;
    }

    private static List<ShotConfig> ValidateShots(
        List<ShotDto?>? shots,
        List<CameraConfig> cameras,
        List<ConfigError> errors)
    {
        var valid = new List<ShotConfig>();

        if (shots is null)
        {
            Missing(errors, "shots");
            return valid;
        }

        for (var index = 0; index < shots.Count; index++)
        {
            var shot = shots[index];
            var field = $"shots[{index}]";
            if (shot is null)
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.FieldInvalid,
                    $"{field} must be an object, not null."));
                continue;
            }

            var id = RequiredText(shot.Id, $"{field}.id", errors);
            var name = RequiredText(shot.Name, $"{field}.name", errors);
            var cameraId = RequiredText(shot.CameraId, $"{field}.cameraId", errors);

            if (cameraId is not null)
            {
                var camera = cameras.FirstOrDefault(c => c.Id == cameraId);
                if (camera is null)
                {
                    errors.Add(new ConfigError(
                        ConfigErrorCodes.ShotCameraUnknown,
                        $"{field}.cameraId '{cameraId}' is not a configured camera. Add that camera to cameras[] or change the shot."));
                    cameraId = null;
                }
                else if (camera.Kind == CameraKind.Fixed)
                {
                    errors.Add(new ConfigError(
                        ConfigErrorCodes.ShotCameraNotPtz,
                        $"{field}.cameraId '{cameraId}' is a fixed camera and cannot hold a shot. Shots may only reference 'ptz' cameras."));
                    cameraId = null;
                }
            }

            var size = OptionalShotSize(shot.Size, $"{field}.size", errors);

            if (id is null || name is null || cameraId is null)
            {
                continue;
            }

            valid.Add(new ShotConfig(id, cameraId, name, shot.PanCounts, shot.TiltCounts, shot.ZoomCounts, size));
        }

        AddDuplicateErrors(
            valid,
            shot => shot.Id,
            ConfigErrorCodes.ShotIdDuplicate,
            "Shot id '{0}' appears more than once. Shot ids must be unique.",
            errors);

        return valid;
    }

    private static ShotSize? OptionalShotSize(string? size, string field, List<ConfigError> errors)
    {
        if (string.IsNullOrWhiteSpace(size))
        {
            if (size is not null)
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.ShotSizeInvalid,
                    $"{field} must be 'full', 'waist' or 'close'; found '{size}'."));
            }

            return null;
        }

        return size.ToLowerInvariant() switch
        {
            "full" => ShotSize.Full,
            "waist" => ShotSize.Waist,
            "close" => ShotSize.Close,
            _ => InvalidSize(),
        };

        ShotSize? InvalidSize()
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.ShotSizeInvalid,
                $"{field} must be 'full', 'waist' or 'close'; found '{size}'."));
            return null;
        }
    }

    private static PreviewsConfig? ValidatePreviews(PreviewsDto? previews, List<ConfigError> errors)
    {
        if (previews is null)
        {
            Missing(errors, "previews");
            return null;
        }

        var bandwidth = previews.Bandwidth;
        if (bandwidth is null)
        {
            Missing(errors, "previews.bandwidth");
            return null;
        }

        if (bandwidth is < 0 or > 100)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.PreviewsBandwidthInvalid,
                $"previews.bandwidth must be between 0 (lowest) and 100 (highest); found {bandwidth}."));
            return null;
        }

        return new PreviewsConfig(bandwidth.Value);
    }

    private static UiConfig? ValidateUi(UiDto? ui, List<ConfigError> errors)
    {
        if (ui is null)
        {
            Missing(errors, "ui");
            return null;
        }

        if (ui.Kiosk is null)
        {
            Missing(errors, "ui.kiosk");
            return null;
        }

        return new UiConfig(ui.Kiosk.Value);
    }

    private static LoggingConfig? ValidateLogging(LoggingDto? logging, List<ConfigError> errors)
    {
        if (logging is null)
        {
            Missing(errors, "logging");
            return null;
        }

        if (string.IsNullOrWhiteSpace(logging.Level))
        {
            Missing(errors, "logging.level");
            return null;
        }

        var level = logging.Level.ToLowerInvariant() switch
        {
            "debug" => LogLevel.Debug,
            "information" => LogLevel.Information,
            "warning" => LogLevel.Warning,
            "error" => LogLevel.Error,
            _ => (LogLevel?)null,
        };

        if (level is null)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.LoggingLevelInvalid,
                $"logging.level '{logging.Level}' is not a level. Use Debug, Information, Warning or Error."));
            return null;
        }

        return new LoggingConfig(level.Value);
    }

    private static void ValidateCalibrationFile(string path, List<ConfigError> errors)
    {
        if (!File.Exists(path))
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.CalibrationMissing,
                $"Calibration file '{path}' does not exist. Point calibrationFile at calibration/cameras.json " +
                "(the shared shape is documented in calibration/schema.md), or run the calibration tool to create it."));
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schemaVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var versionNumber) ||
                versionNumber != SupportedSchemaVersion ||
                !root.TryGetProperty("cameras", out var cameras) ||
                cameras.ValueKind != JsonValueKind.Array)
            {
                errors.Add(new ConfigError(
                    ConfigErrorCodes.CalibrationInvalid,
                    $"Calibration file '{path}' is not the shared shape: expected schemaVersion 1 and a cameras array " +
                    "(see calibration/schema.md)."));
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            errors.Add(new ConfigError(
                ConfigErrorCodes.CalibrationInvalid,
                $"Calibration file '{path}' is not valid JSON: {exception.Message}"));
        }
    }

    private static string ResolveCalibrationPath(string configPath, string calibrationFile)
    {
        var directory = Path.GetDirectoryName(configPath) ?? Directory.GetCurrentDirectory();
        var combined = Path.IsPathRooted(calibrationFile)
            ? calibrationFile
            : Path.Combine(directory, calibrationFile);

        return Path.GetFullPath(combined);
    }

    private static string? RequiredText(string? value, string field, List<ConfigError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Missing(errors, field);
            return null;
        }

        return value;
    }

    private static void Missing(List<ConfigError> errors, string field) =>
        errors.Add(new ConfigError(
            ConfigErrorCodes.FieldMissing,
            $"'{field}' is required and must not be empty. See docs/config/schema.md for the field list."));

    private static void AddDuplicateErrors<T>(
        IEnumerable<T> items,
        Func<T, string> key,
        string code,
        string messageFormat,
        List<ConfigError> errors)
    {
        foreach (var group in items.GroupBy(key).Where(group => group.Count() > 1))
        {
            errors.Add(new ConfigError(code, string.Format(messageFormat, group.Key)));
        }
    }

    private static string Describe(JsonException exception)
    {
        var position = exception.LineNumber is null
            ? string.Empty
            : $" at line {exception.LineNumber + 1}, position {exception.BytePositionInLine + 1}";
        return exception.Message + position;
    }

    private sealed class ConfigDto
    {
        public int? SchemaVersion { get; set; }

        public SwitcherDto? Switcher { get; set; }

        public List<CameraDto?>? Cameras { get; set; }

        public string? CalibrationFile { get; set; }

        public List<ShotDto?>? Shots { get; set; }

        public PreviewsDto? Previews { get; set; }

        public UiDto? Ui { get; set; }

        public LoggingDto? Logging { get; set; }
    }

    private sealed class SwitcherDto
    {
        public string? Host { get; set; }

        public int? Port { get; set; }
    }

    private sealed class CameraDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public string? Model { get; set; }

        public string? Host { get; set; }

        public string? Kind { get; set; }

        public int? SwitcherInput { get; set; }

        public string? NdiName { get; set; }
    }

    private sealed class ShotDto
    {
        public string? Id { get; set; }

        public string? CameraId { get; set; }

        public string? Name { get; set; }

        public int? PanCounts { get; set; }

        public int? TiltCounts { get; set; }

        public int? ZoomCounts { get; set; }

        public string? Size { get; set; }
    }

    private sealed class PreviewsDto
    {
        public int? Bandwidth { get; set; }
    }

    private sealed class UiDto
    {
        public bool? Kiosk { get; set; }
    }

    private sealed class LoggingDto
    {
        public string? Level { get; set; }
    }
}
