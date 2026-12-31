using System.Diagnostics;
using System.Runtime.InteropServices;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Previews;

/// <summary>
/// One NDI receiver, one Camera. The receiver is created with the configured
/// <c>previews.bandwidth</c> value (the example and the documented budget use <c>0</c>, the lowest
/// proxy) and <c>colour=BGRX_BGRA</c>. At the lowest setting the preview is the 640x360 proxy the
/// research measured; at higher settings it is whatever the sender provides. Frames are copied out
/// of the native buffer before the capture call returns; nothing above this class ever sees an NDI
/// pointer.
/// </summary>
internal sealed class NdiPreviewSource : IPreviewSource
{
    private readonly Lock _gate = new();
    private readonly NdiRuntime? _runtime;
    private readonly Func<string?> _preflight;
    private readonly IAppLog _log;
    private readonly int _bandwidth;
    private readonly PreviewFrameTap? _tap;

    private IntPtr _receiver;
    private bool _disposed;
    private bool _loggedFirstDrop;
    private long _droppedFrames;
    private string? _lastError;
    private PreviewSourceState _state = PreviewSourceState.Stopped;

    internal NdiPreviewSource(
        string cameraId,
        string cameraName,
        string ndiName,
        int bandwidth,
        NdiRuntime? runtime,
        Func<string?> preflight,
        IAppLog log,
        PreviewFrameTap? tap = null)
    {
        CameraId = cameraId;
        CameraName = cameraName;
        NdiName = ndiName;
        _bandwidth = bandwidth;
        _runtime = runtime;
        _preflight = preflight;
        _log = log;
        _tap = tap;
    }

    internal PreviewFrameTap? Tap => _tap;

    public string CameraId { get; }

    public string CameraName { get; }

    public string NdiName { get; }

    public PreviewSourceState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public long DroppedFrames
    {
        get
        {
            lock (_gate)
            {
                return _droppedFrames;
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    internal bool IsDisposed
    {
        get
        {
            lock (_gate)
            {
                return _disposed;
            }
        }
    }

    public bool Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_receiver != IntPtr.Zero)
            {
                return true;
            }

            if (_runtime is null || _runtime.IsDisposed)
            {
                return Unavailable(_preflight() ?? "Preview unavailable — the NDI runtime is not open.");
            }

            if (_preflight() is { } reason)
            {
                return Unavailable(reason);
            }

            var name = Marshal.StringToCoTaskMemUTF8(NdiName);
            var receiverName = Marshal.StringToCoTaskMemUTF8($"ShoresVid {CameraId} preview");
            try
            {
                var create = new NdiRecvCreateV3
                {
                    SourceToConnectTo = new NdiSource
                    {
                        NdiName = name,
                        UrlAddress = IntPtr.Zero,
                    },
                    ColorFormat = NdiNative.ColorFormatBgrxBgrc,
                    Bandwidth = _bandwidth,
                    AllowVideoFields = false,
                    RecvName = receiverName,
                };

                _receiver = NdiNative.NDIlib_recv_create_v3(ref create);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
                Marshal.FreeCoTaskMem(receiverName);
            }

            if (_receiver == IntPtr.Zero)
            {
                _state = PreviewSourceState.Faulted;
                _lastError =
                    $"{CameraName}: the NDI runtime could not create a receiver for '{NdiName}'. " +
                    "Check the camera is still advertising that exact name, then retry the Preview.";
                _log.Error(
                    "previews.source.faulted",
                    _lastError,
                    ("camera", CameraId),
                    ("source", NdiName));
                return false;
            }

            _state = PreviewSourceState.Connecting;
            _lastError = null;
            _loggedFirstDrop = false;
            _log.Information(
                "previews.source.started",
                "NDI preview receiver started",
                ("camera", CameraId),
                ("source", NdiName),
                ("bandwidth", _bandwidth));
            return true;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_receiver != IntPtr.Zero)
            {
                NdiNative.NDIlib_recv_destroy(_receiver);
                _receiver = IntPtr.Zero;
                _log.Information(
                    "previews.source.stopped",
                    "NDI preview receiver stopped",
                    ("camera", CameraId),
                    ("source", NdiName));
            }

            _state = PreviewSourceState.Stopped;
        }
    }

    public PreviewFrame? TryReceive(TimeSpan timeout)
    {
        lock (_gate)
        {
            if (_receiver == IntPtr.Zero)
            {
                return null;
            }

            var timeoutMs = timeout <= TimeSpan.Zero
                ? 0u
                : (uint)Math.Min(timeout.TotalMilliseconds, uint.MaxValue);

            var type = NdiNative.NDIlib_recv_capture_v3(
                _receiver,
                out var video,
                IntPtr.Zero,
                IntPtr.Zero,
                timeoutMs);

            // The clock for latency work: read as soon as the call returns, before the copy.
            var arrivalTicks = Stopwatch.GetTimestamp();

            try
            {
                return type switch
                {
                    NdiNative.FrameTypeVideo => Copy(video, arrivalTicks),
                    NdiNative.FrameTypeNone => null,
                    NdiNative.FrameTypeError => CaptureFailed(),
                    NdiNative.FrameTypeStatusChange => StatusChanged(),
                    _ => null,
                };
            }
            catch (Exception exception) when (exception is ArgumentException or OverflowException)
            {
                return Drop(video, exception.Message);
            }
            finally
            {
                if (type == NdiNative.FrameTypeVideo)
                {
                    NdiNative.NDIlib_recv_free_video_v2(_receiver, ref video);
                }
            }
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
            if (_receiver != IntPtr.Zero)
            {
                NdiNative.NDIlib_recv_destroy(_receiver);
                _receiver = IntPtr.Zero;
            }

            _state = PreviewSourceState.Stopped;
        }
    }

    internal PreviewFrame? Copy(NdiVideoFrame video, long arrivalTicks)
    {
        var fourCC = (NdiFourCC)video.FourCC;
        if (!PreviewFrameLayout.TryValidate(video.Xres, video.Yres, video.LineStride, fourCC, out var error))
        {
            return Drop(video, error ?? "The frame layout was not usable.");
        }

        var frame = PreviewFrame.CopyFromPointer(
            video.Xres,
            video.Yres,
            video.LineStride,
            fourCC,
            video.Data,
            arrivalTicks);

        if (_tap is not null)
        {
            try
            {
                _tap.Publish(frame);
            }
            catch (ObjectDisposedException)
            {
                // The preview module is shutting down; the tile still gets the frame.
            }
        }

        _state = PreviewSourceState.Receiving;
        _lastError = null;
        return frame;
    }

    private PreviewFrame? Drop(NdiVideoFrame video, string reason)
    {
        _droppedFrames++;
        _lastError = reason;

        if (!_loggedFirstDrop)
        {
            _loggedFirstDrop = true;
            _log.Warning(
                "previews.source.dropped-frame",
                "Discarded a preview frame with an unusable layout",
                ("camera", CameraId),
                ("source", NdiName),
                ("geometry", $"{video.Xres}x{video.Yres}"),
                ("fourcc", NdiVideoFormat.Tag(video.FourCC)),
                ("stride", video.LineStride),
                ("reason", reason));
        }

        return null;
    }

    private PreviewFrame? CaptureFailed()
    {
        var wasFaulted = _state == PreviewSourceState.Faulted;
        _state = PreviewSourceState.Faulted;
        _lastError =
            $"{CameraName}: the NDI receiver reported an error. The camera may have gone off the network; " +
            "ShoresVid will keep the tile and try again on the next Start.";

        if (!wasFaulted)
        {
            _log.Warning(
                "previews.source.faulted",
                _lastError,
                ("camera", CameraId),
                ("source", NdiName));
        }

        return null;
    }

    private PreviewFrame? StatusChanged()
    {
        _log.Information(
            "previews.source.status-change",
            "NDI reported a connection status change",
            ("camera", CameraId),
            ("source", NdiName));
        return null;
    }

    private bool Unavailable(string reason)
    {
        _state = PreviewSourceState.Unavailable;
        _lastError = reason;
        _log.Warning(
            "previews.source.unavailable",
            reason,
            ("camera", CameraId),
            ("source", NdiName));
        return false;
    }
}
