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

/// <summary>How much of the person a saved Shot frames. Optional on a Shot so old configs stay valid.</summary>
public enum ShotSize
{
    Full,
    Waist,
    Close,
}

public sealed record ShotConfig(
    string Id,
    string CameraId,
    string Name,
    int? PanCounts,
    int? TiltCounts,
    int? ZoomCounts,
    ShotSize? Size = null)
{
    public string? SizeKey => Size switch
    {
        ShotSize.Full => "full",
        ShotSize.Waist => "waist",
        ShotSize.Close => "close",
        _ => null,
    };
}

public sealed record PreviewsConfig(int Bandwidth);

public sealed record UiConfig(bool Kiosk);

public sealed record LoggingConfig(LogLevel Level);
