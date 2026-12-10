using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ShoresVid.Core.Previews;

namespace ShoresVid.App.Operator;

/// <summary>
/// Draws one <see cref="PreviewFrame"/> by copying it row-by-row at the frame's stride into a
/// BGRA bitmap. The control shows nothing when there is no frame; the tile overlays its labelled
/// placeholder, so an absent picture is never a black rectangle.
/// </summary>
public sealed class PreviewSurface : Control
{
    public static readonly StyledProperty<PreviewFrame?> FrameProperty =
        AvaloniaProperty.Register<PreviewSurface, PreviewFrame?>(nameof(Frame));

    private WriteableBitmap? _bitmap;
    private PreviewFrame? _rendered;

    static PreviewSurface()
    {
        AffectsRender<PreviewSurface>(FrameProperty);
    }

    public PreviewFrame? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var frame = Frame;
        if (frame is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        if (!ReferenceEquals(frame, _rendered))
        {
            _rendered = frame;
            BuildBitmap(frame);
        }

        if (_bitmap is null)
        {
            return;
        }

        // Keep the picture's shape and centre it; the surrounding panel supplies the letterbox.
        var scale = Math.Min(Bounds.Width / frame.Width, Bounds.Height / frame.Height);
        var width = frame.Width * scale;
        var height = frame.Height * scale;
        context.DrawImage(
            _bitmap,
            new Rect(
                (Bounds.Width - width) / 2,
                (Bounds.Height - height) / 2,
                width,
                height));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _bitmap?.Dispose();
        _bitmap = null;
        _rendered = null;
    }

    private void BuildBitmap(PreviewFrame frame)
    {
        _bitmap?.Dispose();
        _bitmap = null;

        if (!PreviewBitmap.Supports(frame))
        {
            return;
        }

        WriteableBitmap? bitmap = null;

        try
        {
            if (!MemoryMarshal.TryGetArray<byte>(frame.Pixels, out var source))
            {
                return;
            }

            bitmap = new WriteableBitmap(
                new PixelSize(frame.Width, frame.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);

            using (var target = bitmap.Lock())
            {
                var rowBytes = frame.Width * 4;
                for (var row = 0; row < frame.Height; row++)
                {
                    Marshal.Copy(
                        source.Array!,
                        source.Offset + (row * frame.Stride),
                        target.Address + (row * target.RowBytes),
                        rowBytes);
                }
            }

            _bitmap = bitmap;
        }
        catch (ObjectDisposedException)
        {
            // The frame was retired between the binding update and this render. Draw nothing;
            // the tile's placeholder is the honest state, not a stale or black picture.
            bitmap?.Dispose();
        }
    }
}
