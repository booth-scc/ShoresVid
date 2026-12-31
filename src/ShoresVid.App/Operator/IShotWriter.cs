using ShoresVid.Core.Cameras;
using ShoresVid.Core.Configuration;

namespace ShoresVid.App.Operator;

/// <summary>
/// The screen's whole shot-writing surface. The production implementation wraps
/// <see cref="ShotStore"/>; a fake can refuse without touching a file. Saving never moves a camera.
/// </summary>
public interface IShotWriter
{
    ShotSaveResult Save(
        string configPath,
        string cameraId,
        string name,
        CameraPosition? position,
        ShotSize? size = null);
}

/// <summary>Adapts the Core file writer to the screen's port. There is no policy here.</summary>
public sealed class ConfigShotWriter : IShotWriter
{
    public ShotSaveResult Save(
        string configPath,
        string cameraId,
        string name,
        CameraPosition? position,
        ShotSize? size = null) =>
        ShotStore.Save(configPath, cameraId, name, position, size);
}
