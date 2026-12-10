using System.Runtime.InteropServices;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Previews;

/// <summary>Either an initialised runtime, or the reason previews cannot run.</summary>
public sealed record NdiRuntimeOpenResult(NdiRuntime? Runtime, NdiRuntimeInfo Info);

/// <summary>
/// The global NDI runtime: one per process. Opening is deliberately paranoid: locate the DLL,
/// load it, probe every export this module calls, and only then initialise. None of those failures
/// throws; each returns an <see cref="NdiRuntimeInfo"/> the screen can show while the rest of the
/// app runs.
/// </summary>
public sealed class NdiRuntime : IDisposable
{
    private readonly Lock _gate = new();
    private IntPtr _module;
    private bool _destroyed;

    internal NdiRuntime(string runtimePath, IntPtr module)
    {
        RuntimePath = runtimePath;
        _module = module;
    }

    public string RuntimePath { get; }

    public bool IsDisposed
    {
        get
        {
            lock (_gate)
            {
                return _destroyed;
            }
        }
    }

    public static NdiRuntimeOpenResult TryOpen(NdiRuntimeOptions? options = null, IAppLog? log = null)
    {
        if (!NdiRuntimeLocator.TryLocate(options, out var path, out var searched) || path is null)
        {
            var missing = NdiRuntimeInfo.RuntimeNotFound(searched);
            log?.Error("ndi.runtime.unavailable", missing.Message, ("searched", searched));
            return new NdiRuntimeOpenResult(null, missing);
        }

        IntPtr module;
        try
        {
            module = NativeLibrary.Load(path);
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or IOException)
        {
            var failed = NdiRuntimeInfo.Faulted(
                $"the NDI runtime at '{path}' could not be loaded: {exception.Message}. " +
                "Reinstall NDI Tools 6 from https://ndi.video/tools/.");
            log?.Error("ndi.runtime.unavailable", failed.Message, ("path", path));
            return new NdiRuntimeOpenResult(null, failed);
        }

        foreach (var export in NdiNative.RequiredExports)
        {
            if (!NativeLibrary.TryGetExport(module, export, out _))
            {
                NativeLibrary.Free(module);
                var missing = NdiRuntimeInfo.ExportMissing(path, export);
                log?.Error("ndi.runtime.unavailable", missing.Message, ("path", path), ("export", export));
                return new NdiRuntimeOpenResult(null, missing);
            }
        }

        NdiNativeLoader.Register(path);

        bool initialised;
        try
        {
            initialised = NdiNative.NDIlib_initialize();
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            NativeLibrary.Free(module);
            var failed = NdiRuntimeInfo.Faulted(
                $"the NDI runtime at '{path}' could not be called: {exception.Message}. " +
                "Reinstall NDI Tools 6 from https://ndi.video/tools/.");
            log?.Error("ndi.runtime.unavailable", failed.Message, ("path", path));
            return new NdiRuntimeOpenResult(null, failed);
        }

        if (!initialised)
        {
            NativeLibrary.Free(module);
            var failed = NdiRuntimeInfo.InitialiseFailed(path);
            log?.Error("ndi.runtime.unavailable", failed.Message, ("path", path));
            return new NdiRuntimeOpenResult(null, failed);
        }

        log?.Information("ndi.runtime.opened", "NDI runtime opened", ("path", path));
        return new NdiRuntimeOpenResult(new NdiRuntime(path, module), NdiRuntimeInfo.Ready(path));
    }

    /// <summary>
    /// Release the global runtime and the module handle. The NDI runtime can leave the process
    /// unable to exit after this call returns (research §1), which is why
    /// <see cref="PreviewEngine.Shutdown"/> runs it on a bounded background thread and why the app
    /// exits the process after a session that opened it. Dispose is idempotent so a watchdog and a
    /// finally block can both call it.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_destroyed)
            {
                return;
            }

            _destroyed = true;
            try
            {
                NdiNative.NDIlib_destroy();
            }
            finally
            {
                if (_module != IntPtr.Zero)
                {
                    NativeLibrary.Free(_module);
                    _module = IntPtr.Zero;
                }
            }
        }
    }
}
