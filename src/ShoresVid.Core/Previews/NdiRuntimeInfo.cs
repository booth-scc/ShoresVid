namespace ShoresVid.Core.Previews;

/// <summary>Where to look for the NDI runtime, and whether previews can run at all.</summary>
public enum NdiRuntimeStatus
{
    Ready,
    RuntimeNotFound,
    ExportMissing,
    InitialiseFailed,
    Faulted,
}

/// <summary>
/// The preview module's startup state. Every non-ready status carries one sentence that says what
/// is wrong and what to do; the screen renders <see cref="Message"/> verbatim instead of a stack
/// trace, and the rest of the app keeps running.
/// </summary>
public sealed record NdiRuntimeInfo(
    NdiRuntimeStatus Status,
    string Message,
    string? RuntimePath = null,
    string? MissingExport = null)
{
    public const string UnavailablePrefix = "Preview unavailable — ";

    public bool IsAvailable => Status == NdiRuntimeStatus.Ready;

    public static NdiRuntimeInfo Ready(string runtimePath) =>
        new(NdiRuntimeStatus.Ready, $"NDI runtime ready ({runtimePath}).", runtimePath);

    public static NdiRuntimeInfo RuntimeNotFound(string searched) =>
        new(
            NdiRuntimeStatus.RuntimeNotFound,
            UnavailablePrefix + "NDI runtime not found. " +
            $"ShoresVid looked for {NdiRuntimeLocator.LibraryFileName} in: {searched}. " +
            "Install NDI Tools 6 from https://ndi.video/tools/ or set NDI_RUNTIME_DIR_V6 to the folder " +
            "that contains the DLL, then restart ShoresVid.");

    public static NdiRuntimeInfo ExportMissing(string runtimePath, string export) =>
        new(
            NdiRuntimeStatus.ExportMissing,
            UnavailablePrefix +
            $"the NDI runtime at '{runtimePath}' does not export '{export}'. " +
            "ShoresVid is pinned to the NDI 6 ABI: update NDI Tools to 6.x (https://ndi.video/tools/) " +
            "or point NDI_RUNTIME_DIR_V6 at an NDI 6 runtime.",
            runtimePath,
            export);

    public static NdiRuntimeInfo InitialiseFailed(string runtimePath) =>
        new(
            NdiRuntimeStatus.InitialiseFailed,
            UnavailablePrefix +
            $"the NDI runtime at '{runtimePath}' loaded but NDIlib_initialize returned false. " +
            "Restart ShoresVid; if it persists, reinstall NDI Tools 6 from https://ndi.video/tools/.",
            runtimePath);

    public static NdiRuntimeInfo Faulted(string message) =>
        new(NdiRuntimeStatus.Faulted, UnavailablePrefix + message);
}
