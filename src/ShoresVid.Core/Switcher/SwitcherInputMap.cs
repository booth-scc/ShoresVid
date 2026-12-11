using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Switcher;

/// <summary>
/// The camera-to-input link resolved once at config load (gaps.md G9). It is a snapshot: a
/// later change to the config object cannot silently re-point a camera, and an input that no
/// camera claims is reported as unmapped rather than guessed.
/// </summary>
public sealed class SwitcherInputMap
{
    private readonly IReadOnlyDictionary<int, string> _cameraByInput;
    private readonly IReadOnlyDictionary<string, int> _inputByCamera;

    private SwitcherInputMap(
        IReadOnlyDictionary<int, string> cameraByInput,
        IReadOnlyDictionary<string, int> inputByCamera)
    {
        _cameraByInput = cameraByInput;
        _inputByCamera = inputByCamera;
    }

    public static SwitcherInputMap FromCameras(IEnumerable<CameraConfig> cameras)
    {
        ArgumentNullException.ThrowIfNull(cameras);

        var cameraByInput = new Dictionary<int, string>();
        var inputByCamera = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var camera in cameras)
        {
            if (!cameraByInput.TryAdd(camera.SwitcherInput, camera.Id))
            {
                throw new ArgumentException(
                    $"Switcher input {camera.SwitcherInput} is claimed by both " +
                    $"'{cameraByInput[camera.SwitcherInput]}' and '{camera.Id}'.",
                    nameof(cameras));
            }

            inputByCamera.Add(camera.Id, camera.SwitcherInput);
        }

        return new SwitcherInputMap(cameraByInput, inputByCamera);
    }

    public bool TryGetCameraId(int input, out string? cameraId) =>
        _cameraByInput.TryGetValue(input, out cameraId);

    public bool TryGetInput(string cameraId, out int input) =>
        _inputByCamera.TryGetValue(cameraId, out input);
}
