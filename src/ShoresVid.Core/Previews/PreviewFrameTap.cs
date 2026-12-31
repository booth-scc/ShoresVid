using System.Diagnostics;

namespace ShoresVid.Core.Previews;

/// <summary>
/// A bounded latest-frame tap for one Camera, fed by that Camera's existing single NDI receiver.
/// It holds at most one copied frame: a newer frame replaces the previous one and increments
/// <see cref="ReplacedFrames"/>; a consumer takes ownership of a copy and must dispose it before its
/// tick ends. The tile's own frame is never handed out or disposed here, so a tile and Follow read
/// the same receiver without a second receiver and without sharing one pooled buffer.
/// </summary>
public sealed class PreviewFrameTap : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _available = new(0, 1);
    private readonly Func<long> _nowTicks;
    private readonly long _timestampFrequency;
    private PreviewFrame? _latest;
    private long? _lastArrivalTicks;
    private long _publishedFrames;
    private long _replacedFrames;
    private long _staleFrames;
    private long _takenFrames;
    private bool _disposed;

    public PreviewFrameTap(string cameraId, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        CameraId = cameraId;
        // PreviewFrame.ArrivalTicks is Stopwatch.GetTimestamp; TimeProvider.System uses the same
        // clock, and internal tests can supply a deterministic provider.
        _nowTicks = clock is null ? Stopwatch.GetTimestamp : clock.GetTimestamp;
        _timestampFrequency = clock is null ? Stopwatch.Frequency : clock.TimestampFrequency;
    }

    public string CameraId { get; }

    /// <summary>Frames accepted by the tap, whether or not a consumer took them.</summary>
    public long PublishedFrames
    {
        get
        {
            lock (_gate)
            {
                return _publishedFrames;
            }
        }
    }

    /// <summary>Frames that were replaced by a newer frame before a consumer took them.</summary>
    public long ReplacedFrames
    {
        get
        {
            lock (_gate)
            {
                return _replacedFrames;
            }
        }
    }

    /// <summary>Frames discarded by <see cref="TryTakeLatest"/> because they were too old.</summary>
    public long StaleFrames
    {
        get
        {
            lock (_gate)
            {
                return _staleFrames;
            }
        }
    }

    /// <summary>Frames handed to a consumer, who then owns and must dispose them.</summary>
    public long TakenFrames
    {
        get
        {
            lock (_gate)
            {
                return _takenFrames;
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

    /// <summary>
    /// Copy <paramref name="frame"/> into the single slot. The caller keeps its frame and remains
    /// responsible for disposing it. A disposed tap refuses the frame without keeping a copy.
    /// </summary>
    internal void Publish(PreviewFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        // Copy outside the lock so a consumer taking the previous frame is never blocked by the
        // pixel copy; PreviewFrame owns its pooled buffer once copied.
        PreviewFrame copy;
        try
        {
            copy = PreviewFrame.Copy(
                frame.Width,
                frame.Height,
                frame.Stride,
                frame.FourCC,
                frame.Pixels.Span,
                frame.ArrivalTicks);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        var wake = false;
        lock (_gate)
        {
            if (_disposed)
            {
                copy.Dispose();
                throw new ObjectDisposedException(nameof(PreviewFrameTap));
            }

            if (_latest is null)
            {
                wake = true;
            }
            else
            {
                _latest.Dispose();
                _replacedFrames++;
            }

            _latest = copy;
            _lastArrivalTicks = frame.ArrivalTicks;
            _publishedFrames++;
        }

        if (wake)
        {
            try
            {
                _available.Release();
            }
            catch (SemaphoreFullException)
            {
                // A previous signal is still pending; the slot already holds the latest frame.
            }
        }
    }

    /// <summary>
    /// True when this Camera's receiver has published a frame within <paramref name="maxAge"/>.
    /// This does not consume the latest slot, so it can be checked before starting perception
    /// without stealing the frame the perception worker will read.
    /// </summary>
    public bool HasFreshFrame(TimeSpan maxAge)
    {
        if (maxAge < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        }

        lock (_gate)
        {
            if (_disposed || _lastArrivalTicks is not { } arrival)
            {
                return false;
            }

            return !IsStale(arrival, maxAge);
        }
    }

    /// <summary>
    /// Take the latest frame if one exists and is no older than <paramref name="maxAge"/>. The
    /// caller owns the returned frame and must dispose it. A stale frame is discarded and the next
    /// call behaves as a missing frame.
    /// </summary>
    public PreviewFrame? TryTakeLatest(TimeSpan maxAge)
    {
        if (maxAge < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        }

        PreviewFrame? stale = null;
        PreviewFrame? taken = null;

        lock (_gate)
        {
            if (_disposed || _latest is null)
            {
                return null;
            }

            if (IsStale(_latest.ArrivalTicks, maxAge))
            {
                stale = _latest;
                _latest = null;
                _staleFrames++;
            }
            else
            {
                taken = _latest;
                _latest = null;
                _takenFrames++;
            }
        }

        stale?.Dispose();
        return taken;
    }

    /// <summary>
    /// Wait until a frame is published, then take the latest one. Returns null when the timeout
    /// expires or the tap is disposed; cancellation throws <see cref="OperationCanceledException"/>.
    /// The caller owns and must dispose the returned frame.
    /// </summary>
    public async Task<PreviewFrame?> WaitForLatestAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        if (IsDisposed)
        {
            return null;
        }

        try
        {
            if (timeout == Timeout.InfiniteTimeSpan)
            {
                await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (!await _available.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }
        catch (ObjectDisposedException)
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed || _latest is null)
            {
                return null;
            }

            var frame = _latest;
            _latest = null;
            _takenFrames++;
            return frame;
        }
    }

    public void Dispose()
    {
        PreviewFrame? latest;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            latest = _latest;
            _latest = null;
        }

        latest?.Dispose();

        // Wake a waiting consumer so it can observe disposal and exit; the signal is bounded to one
        // pending waiter by the semaphore.
        try
        {
            _available.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private bool IsStale(long arrivalTicks, TimeSpan maxAge)
    {
        var ageTicks = _nowTicks() - arrivalTicks;
        if (ageTicks <= 0)
        {
            return false;
        }

        if (maxAge == TimeSpan.Zero)
        {
            return true;
        }

        // Convert through seconds using the clock's timestamp frequency so a non-default
        // frequency (or a deterministic test clock) is also correct.
        var ageSeconds = (double)ageTicks / _timestampFrequency;
        return ageSeconds > maxAge.TotalSeconds;
    }
}
