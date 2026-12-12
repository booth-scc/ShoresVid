using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Configuration;

/// <summary>The validated configuration the app runs from.</summary>
public sealed record ShoresVidConfig(
    int SchemaVersion,
    SwitcherConfig Switcher,
    IReadOnlyList<CameraConfig> Cameras,
    string CalibrationFile,
    IReadOnlyList<ShotConfig> Shots,
    PreviewsConfig Previews,
    UiConfig Ui,
    LoggingConfig Logging);

public sealed record SwitcherConfig(string Host, int Port);

public enum CameraKind
{
    Ptz,
    Fixed,
}

public sealed record CameraConfig(
    string Id,
    string Name,
    string Model,
    string Host,
    CameraKind Kind,
    int SwitcherInput,
    string NdiName);

public sealed record ShotConfig(
    string Id,
    string CameraId,
    string Name,
    int? PanCounts,
    int? TiltCounts,
    int? ZoomCounts);

public sealed record PreviewsConfig(int Bandwidth);

public sealed record UiConfig(bool Kiosk);

public sealed record LoggingConfig(LogLevel Level);
