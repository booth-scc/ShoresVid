using System.Buffers;

namespace ShoresVid.Core.Previews;

/// <summary>
/// One picture, copied out of the NDI receive buffer into a pooled array. The native buffer is
/// only valid until the capture call returns, so nothing here aliases it: the copy is the frame.
/// </summary>
/// <remarks>
/// <see cref="Stride"/> is always positive and the rows are top-down after a copy. The pixels are
/// not tightened to <c>Width * bytesPerPixel</c>: senders may pad rows, and keeping the source
/// stride means one copy instead of a row loop. <see cref="Row"/> is the supported way to read a
/// row. Dispose returns the array to <see cref="ArrayPool{T}.Shared"/>; a frame held past its
/// useful life is a leak of pool memory, not a correctness bug.
/// </remarks>
public sealed class PreviewFrame : IDisposable
{
    private byte[]? _buffer;
    private readonly int _length;

    private PreviewFrame(
        int width,
        int height,
        int stride,
        NdiFourCC fourCC,
        long arrivalTicks,
        byte[] buffer,
        int length)
    {
        Width = width;
        Height = height;
        Stride = stride;
        FourCC = fourCC;
        ArrivalTicks = arrivalTicks;
        _buffer = buffer;
        _length = length;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Bytes between the start of one row and the next, always positive.</summary>
    public int Stride { get; }

    public NdiFourCC FourCC { get; }

    /// <summary>
    /// <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> at the moment the capture call
    /// returned, before the copy. Sender timestamps are not usable across machines (research §1),
    /// so this local tick is the clock for latency and prediction work.
    /// </summary>
    public long ArrivalTicks { get; }

    /// <summary>The copied bytes: exactly <c>Stride * Height</c> long.</summary>
    /// <exception cref="ObjectDisposedException">The frame has been disposed.</exception>
    public ReadOnlyMemory<byte> Pixels =>
        _buffer is null
            ? throw new ObjectDisposedException(nameof(PreviewFrame))
            : _buffer.AsMemory(0, _length);

    public ReadOnlySpan<byte> Row(int row)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Height);
        return Pixels.Span.Slice(row * Stride, Stride);
    }

    /// <summary>
    /// Copy a top-down frame from a managed buffer. Use <see cref="CopyFromPointer"/> for the
    /// bottom-up (negative stride) frames NDI can hand a receiver.
    /// </summary>
    public static PreviewFrame Copy(
        int width,
        int height,
        int stride,
        NdiFourCC fourCC,
        ReadOnlySpan<byte> source,
        long arrivalTicks)
    {
        if (stride < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stride), stride, "A bottom-up frame must be copied with CopyFromPointer.");
        }

        var (positiveStride, length) = Validate(width, height, stride, fourCC);
        if (source.Length < length)
        {
            throw new ArgumentException(
                $"The source holds {source.Length} bytes but a {width}x{height} frame at stride " +
                $"{positiveStride} needs {length}.",
                nameof(source));
        }

        var buffer = ArrayPool<byte>.Shared.Rent(length);
        source[..length].CopyTo(buffer);
        return new PreviewFrame(width, height, positiveStride, fourCC, arrivalTicks, buffer, length);
    }

    /// <summary>
    /// Copy a frame straight out of the NDI buffer. Rows are read at
    /// <c>pointer + row * stride</c>, which for a negative stride walks a bottom-up image and
    /// writes the result top-down.
    /// </summary>
    internal static unsafe PreviewFrame CopyFromPointer(
        int width,
        int height,
        int stride,
        NdiFourCC fourCC,
        IntPtr pointer,
        long arrivalTicks)
    {
        if (pointer == IntPtr.Zero)
        {
            throw new ArgumentNullException(nameof(pointer), "The NDI frame had no pixel data.");
        }

        var (positiveStride, length) = Validate(width, height, stride, fourCC);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        var target = buffer.AsSpan(0, length);
        var data = (byte*)pointer;

        if (stride > 0)
        {
            new ReadOnlySpan<byte>(data, length).CopyTo(target);
        }
        else
        {
            for (var row = 0; row < height; row++)
            {
                new ReadOnlySpan<byte>(data + (row * stride), positiveStride)
                    .CopyTo(target.Slice(row * positiveStride, positiveStride));
            }
        }

        return new PreviewFrame(width, height, positiveStride, fourCC, arrivalTicks, buffer, length);
    }

    public void Dispose()
    {
        var buffer = _buffer;
        _buffer = null;
        if (buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static (int Stride, int Length) Validate(
        int width,
        int height,
        int stride,
        NdiFourCC fourCC)
    {
        if (!PreviewFrameLayout.TryValidate(width, height, stride, fourCC, out var error))
        {
            throw new ArgumentException(error, nameof(width));
        }

        return PreviewFrameLayout.CopyShape(height, stride);
    }
}
