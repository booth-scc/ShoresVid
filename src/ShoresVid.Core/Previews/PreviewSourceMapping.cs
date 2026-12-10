using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Previews;

/// <summary>What discovery says about one Camera's configured <c>ndiName</c>.</summary>
public enum PreviewBindingState
{
    Missing,
    Found,
    Duplicate,
}

/// <summary>
/// One Camera's source binding. A non-<see cref="PreviewBindingState.Found"/> state carries a
/// message naming the fix, because the screen has to render it rather than fall back to a guess.
/// </summary>
public sealed record PreviewBinding(
    string CameraId,
    string CameraName,
    string NdiName,
    PreviewBindingState State,
    string Message)
{
    public bool IsReady => State == PreviewBindingState.Found;
}

/// <summary>
/// Maps configured names onto discovered names. Exact, ordinal matching: a name that differs only
/// in case is missing, not a near-enough pick. Two Cameras sharing a name, or discovery reporting
/// the same name twice, is a duplicate state on every Camera involved.
/// </summary>
public static class PreviewSourceMapping
{
    public static IReadOnlyList<PreviewBinding> Map(
        IReadOnlyList<CameraConfig> cameras,
        IReadOnlyList<string> discoveredNames)
    {
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(discoveredNames);

        var configured = cameras
            .GroupBy(camera => camera.NdiName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var discovered = discoveredNames
            .GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        var bindings = new List<PreviewBinding>(cameras.Count);
        foreach (var camera in cameras)
        {
            var sharedBy = configured[camera.NdiName];
            if (sharedBy.Length > 1)
            {
                bindings.Add(new PreviewBinding(
                    camera.Id,
                    camera.Name,
                    camera.NdiName,
                    PreviewBindingState.Duplicate,
                    $"NDI source '{camera.NdiName}' is configured for more than one Camera " +
                    $"({string.Join(", ", sharedBy.Select(other => other.Id))}). Give each Camera its own " +
                    "ndiName; ShoresVid will not silently pick one."));
                continue;
            }

            if (discovered.TryGetValue(camera.NdiName, out var count) && count > 1)
            {
                bindings.Add(new PreviewBinding(
                    camera.Id,
                    camera.Name,
                    camera.NdiName,
                    PreviewBindingState.Duplicate,
                    $"NDI discovery reports more than one source named '{camera.NdiName}' ({count}). " +
                    $"Rename one on the camera or give {camera.Name} a distinct ndiName; ShoresVid will not " +
                    "silently pick one."));
                continue;
            }

            bindings.Add(discovered.ContainsKey(camera.NdiName)
                ? new PreviewBinding(
                    camera.Id,
                    camera.Name,
                    camera.NdiName,
                    PreviewBindingState.Found,
                    $"{camera.Name}: NDI source '{camera.NdiName}' found.")
                : new PreviewBinding(
                    camera.Id,
                    camera.Name,
                    camera.NdiName,
                    PreviewBindingState.Missing,
                    $"{camera.Name}: no NDI source named '{camera.NdiName}'. Check the camera is switched on " +
                    "with NDI enabled, then set cameras[].ndiName in config.json to the exact name NDI " +
                    "discovery reports."));
        }

        return bindings;
    }
}
