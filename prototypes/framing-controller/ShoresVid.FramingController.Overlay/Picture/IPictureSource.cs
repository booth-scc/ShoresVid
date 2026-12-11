using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Overlay.Picture;

/// <summary>
/// One preview picture, already decoded to BGRA. <see cref="Arrival"/> is the local
/// clock reading when the frame came out of the source; it is the clock the framing
/// controller predicts against, because sender timestamps are not comparable across
/// machines (docs/research/follow-perception.md §1).
/// </summary>
public sealed record PreviewFrame(
    byte[] Bgra,
    int Width,
    int Height,
    int Stride,
    TimeSpan Arrival,
    long Sequence);

/// <summary>
/// The picture seam. Follow needs exactly one thing from a camera: the latest 640x360
/// BGRA preview and the time it arrived. This interface is the whole dependency on NDI so
/// that the framing controller can be rehearsed without a camera.
///
/// A production NDI implementation is a thin <c>NdiPictureSource</c> over the façade in
/// spike/NdiProbe: create the receiver with <c>bandwidth=lowest</c> (the proxy is 640x360)
/// and <c>color=BGRX_BGRA</c>, call <c>NDIlib_recv_capture_v3</c> with a short timeout,
/// copy the pixels out of <c>p_data</c> because the buffer is only valid until
/// <c>NDIlib_recv_free_video_v2</c>, and stamp <see cref="PreviewFrame.Arrival"/> with a
/// <see cref="System.Diagnostics.Stopwatch"/> reading at capture. Do not fake that capture.
/// </summary>
public interface IPictureSource
{
    /// <summary>Shown in the overlay header so a synthetic picture is never mistaken for a camera.</summary>
    string Name { get; }

    int Width { get; }
    int Height { get; }

    /// <summary>The newest frame, or null before the first one arrives.</summary>
    PreviewFrame? TryGetLatestFrame();
}
