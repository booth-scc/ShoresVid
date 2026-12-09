namespace ShoresVid.Calibration.Calibration;

public static class CameraCatalog
{
    public static IReadOnlyList<CameraSpec> All { get; } =
    [
        new("cam-1", "BirdDog X4 Ultra", "192.168.10.183", Fixed: false),
        new("cam-2s", "Maki Ultra", "192.168.10.137", Fixed: true),
        new("cam-3", "BirdDog X4 Ultra", "192.168.10.149", Fixed: false),
        new("cam-4", "BirdDog X4 Ultra", "192.168.10.136", Fixed: false),
    ];

    public static CameraSpec? Find(string id) =>
        All.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}
