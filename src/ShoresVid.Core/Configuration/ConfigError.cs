namespace ShoresVid.Core.Configuration;

/// <summary>A named, actionable configuration failure. The code is stable; the message is for a human.</summary>
public sealed record ConfigError(string Code, string Message)
{
    public override string ToString() => $"{Code}: {Message}";
}

/// <summary>The stable names of every configuration failure the app can report.</summary>
public static class ConfigErrorCodes
{
    public const string FileMissing = "config.file-missing";
    public const string FileUnreadable = "config.file-unreadable";
    public const string JsonInvalid = "config.json-invalid";
    public const string SchemaVersion = "config.schema-version";
    public const string FieldMissing = "config.field-missing";
    public const string FieldInvalid = "config.field-invalid";
    public const string SwitcherHostInvalid = "config.switcher.host-invalid";
    public const string SwitcherPortInvalid = "config.switcher.port-invalid";
    public const string CameraIdDuplicate = "config.camera.id-duplicate";
    public const string CameraKindInvalid = "config.camera.kind-invalid";
    public const string CameraHostInvalid = "config.camera.host-invalid";
    public const string SwitcherInputInvalid = "config.camera.switcher-input-invalid";
    public const string SwitcherInputDuplicate = "config.camera.switcher-input-duplicate";
    public const string ShotIdDuplicate = "config.shot.id-duplicate";
    public const string ShotCameraUnknown = "config.shot.camera-unknown";
    public const string ShotCameraNotPtz = "config.shot.camera-not-ptz";
    public const string ShotSizeInvalid = "config.shot.size-invalid";
    public const string PreviewsBandwidthInvalid = "config.previews.bandwidth-invalid";
    public const string LoggingLevelInvalid = "config.logging.level-invalid";
    public const string CalibrationMissing = "config.calibration.missing";
    public const string CalibrationInvalid = "config.calibration.invalid";
    public const string DataRootNotWritable = "config.data-root-not-writable";
    public const string CliConfigMissingValue = "config.cli.config-missing-value";
    public const string CliConfigRepeated = "config.cli.config-repeated";
    public const string CliUnknownOption = "config.cli.unknown-option";
}
