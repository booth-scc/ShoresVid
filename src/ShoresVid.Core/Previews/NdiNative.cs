using System.Runtime.InteropServices;

namespace ShoresVid.Core.Previews;

/// <summary>
/// The raw NDI 6 entry points the preview module uses. Everything native lives here; the rest of
/// the module works with <see cref="NdiRuntime"/>, frames and sources. The export list below is
/// probed before the first call, so a broken ABI is a sentence on screen, not garbage pixels.
/// </summary>
internal static class NdiNative
{
    internal const int ColorFormatBgrxBgrc = 0;

    internal const int FrameTypeNone = 0;
    internal const int FrameTypeVideo = 1;
    internal const int FrameTypeError = 4;
    internal const int FrameTypeStatusChange = 100;

    /// <summary>Every export the module calls. <c>NDIlib_recv_capture_v3</c> is the canary.</summary>
    internal static readonly string[] RequiredExports =
    [
        "NDIlib_initialize",
        "NDIlib_destroy",
        "NDIlib_find_create_v2",
        "NDIlib_find_wait_for_sources",
        "NDIlib_find_get_current_sources",
        "NDIlib_find_destroy",
        "NDIlib_recv_create_v3",
        "NDIlib_recv_capture_v3",
        "NDIlib_recv_free_video_v2",
        "NDIlib_recv_destroy",
    ];

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool NDIlib_initialize();

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void NDIlib_destroy();

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr NDIlib_find_create_v2(ref NdiFindCreate createSettings);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool NDIlib_find_wait_for_sources(IntPtr instance, uint timeoutMs);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr NDIlib_find_get_current_sources(IntPtr instance, out uint sourceCount);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void NDIlib_find_destroy(IntPtr instance);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr NDIlib_recv_create_v3(ref NdiRecvCreateV3 createSettings);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int NDIlib_recv_capture_v3(
        IntPtr instance,
        out NdiVideoFrame videoFrame,
        IntPtr audioFrame,
        IntPtr metadataFrame,
        uint timeoutMs);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void NDIlib_recv_free_video_v2(IntPtr instance, ref NdiVideoFrame videoFrame);

    [DllImport(NdiRuntimeLocator.LibraryFileName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void NDIlib_recv_destroy(IntPtr instance);
}

/// <summary>
/// Points the DllImport calls above at the runtime the locator found. Without this, resolution
/// depends on PATH, which the installed NDI Tools does not set; with it, an explicit
/// <c>NDI_RUNTIME_DIR_V6</c> or a DLL beside the executable works as documented.
/// </summary>
internal static class NdiNativeLoader
{
    private static readonly Lock Gate = new();
    private static string? _path;
    private static bool _resolverInstalled;

    public static void Register(string path)
    {
        lock (Gate)
        {
            _path = path;
            if (!_resolverInstalled)
            {
                NativeLibrary.SetDllImportResolver(typeof(NdiNative).Assembly, Resolve);
                _resolverInstalled = true;
            }
        }
    }

    private static IntPtr Resolve(
        string libraryName,
        System.Reflection.Assembly assembly,
        DllImportSearchPath? searchPath)
    {
        if (!string.Equals(
                libraryName,
                NdiRuntimeLocator.LibraryFileName,
                StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        var path = Volatile.Read(ref _path);
        return path is not null && NativeLibrary.TryLoad(path, out var handle)
            ? handle
            : IntPtr.Zero;
    }
}
