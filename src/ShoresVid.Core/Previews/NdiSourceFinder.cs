using System.Runtime.InteropServices;

namespace ShoresVid.Core.Previews;

/// <summary>
/// Discovery through <c>NDIlib_find_*</c>. One wait per call: <paramref name="timeout"/> bounds the
/// wait, and <see cref="PreviewSourceDirectory"/> decides whether to try again. Names are returned
/// verbatim and in discovery order; duplicates are kept because the mapper must see them.
/// </summary>
public sealed class NdiSourceFinder : INdiSourceFinder
{
    private readonly Lock _gate = new();
    private IntPtr _finder;
    private bool _disposed;

    public NdiSourceFinder(NdiRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        var create = new NdiFindCreate
        {
            ShowLocalSources = true,
            Groups = IntPtr.Zero,
            ExtraIps = IntPtr.Zero,
        };

        _finder = NdiNative.NDIlib_find_create_v2(ref create);
        if (_finder == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "NDI discovery could not start: NDIlib_find_create_v2 returned null.");
        }
    }

    public IReadOnlyList<string> FindSources(TimeSpan timeout)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var timeoutMs = timeout <= TimeSpan.Zero
                ? 0u
                : (uint)Math.Min(timeout.TotalMilliseconds, uint.MaxValue);
            NdiNative.NDIlib_find_wait_for_sources(_finder, timeoutMs);

            var pointer = NdiNative.NDIlib_find_get_current_sources(_finder, out var count);
            if (pointer == IntPtr.Zero || count == 0)
            {
                return [];
            }

            var names = new string[count];
            var size = Marshal.SizeOf<NdiSource>();
            for (var index = 0; index < count; index++)
            {
                var source = Marshal.PtrToStructure<NdiSource>(IntPtr.Add(pointer, index * size));
                names[index] = Marshal.PtrToStringUTF8(source.NdiName) ?? string.Empty;
            }

            return names;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_finder != IntPtr.Zero)
            {
                NdiNative.NDIlib_find_destroy(_finder);
                _finder = IntPtr.Zero;
            }
        }
    }
}
