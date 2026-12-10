using ShoresVid.Core.Configuration;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

public class SwitcherInputMapTests
{
    [Fact]
    public void The_configured_camera_to_input_mapping_is_resolved_once()
    {
        var map = SwitcherInputMap.FromCameras(Cameras());

        Assert.True(map.TryGetCameraId(1, out var cameraId));
        Assert.Equal("cam-1", cameraId);
        Assert.True(map.TryGetInput("cam-1", out var input));
        Assert.Equal(1, input);
    }

    [Fact]
    public void An_input_with_no_configured_camera_is_not_guessed()
    {
        var map = SwitcherInputMap.FromCameras(Cameras());

        Assert.False(map.TryGetCameraId(1000, out var cameraId));
        Assert.Null(cameraId);
        Assert.False(map.TryGetInput("cam-9", out _));
    }

    [Fact]
    public void A_mapping_changed_after_load_is_not_inferred()
    {
        var cameras = Cameras();
        var map = SwitcherInputMap.FromCameras(cameras);

        cameras[0] = cameras[0] with { SwitcherInput = 9 };

        Assert.True(map.TryGetCameraId(1, out var cameraId));
        Assert.Equal("cam-1", cameraId);
        Assert.False(map.TryGetCameraId(9, out _));
    }

    [Fact]
    public void A_duplicate_input_is_rejected_rather_than_silently_overwritten()
    {
        var cameras = Cameras();
        cameras[1] = cameras[1] with { SwitcherInput = 1 };

        Assert.Throws<ArgumentException>(() => SwitcherInputMap.FromCameras(cameras));
    }

    private static List<CameraConfig> Cameras() =>
    [
        new("cam-1", "Cam-1", "BirdDog X4 Ultra", "192.168.10.183", CameraKind.Ptz, 1, "CAM-1"),
        new("cam-2s", "Cam-2S Maki", "Maki Ultra", "192.168.10.137", CameraKind.Fixed, 2, "CAM-2S"),
        new("cam-3", "Cam-3", "BirdDog X4 Ultra", "192.168.10.149", CameraKind.Ptz, 3, "CAM-3"),
        new("cam-4", "Cam-4", "BirdDog X4 Ultra", "192.168.10.136", CameraKind.Ptz, 4, "CAM-4"),
    ];
}
