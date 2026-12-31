using System.Diagnostics;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Previews;
using ShoresVid.Core.Tests.Actuation;

namespace ShoresVid.Core.Tests.Previews;

/// <summary>
/// The latest-frame tap is the one bridge from the existing single NDI receiver to Follow's
/// perception. It holds at most one frame, never owns the tile's frame, and hands a fresh copy to
/// the consumer who must dispose it before the tick ends.
/// </summary>
public class PreviewFrameTapTests
{
    private const int Width = 4;
    private const int Height = 2;
    private const int Stride = Width * 4;

    private static PreviewFrame Frame(byte fill, long? arrivalTicks = null)
    {
        var source = new byte[Stride * Height];
        source.AsSpan().Fill(fill);
        return PreviewFrame.Copy(
            Width, Height, Stride, NdiFourCC.Bgra, source, arrivalTicks ?? Stopwatch.GetTimestamp());
    }

    [Fact]
    public void A_taken_frame_is_a_copy_so_the_tile_keeps_its_own_frame()
    {
        using var tap = new PreviewFrameTap("cam-1");
        using var tileFrame = Frame(0x11);

        tap.Publish(tileFrame);
        using var followFrame = Assert.IsType<PreviewFrame>(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));

        Assert.NotSame(tileFrame, followFrame);
        Assert.Equal(tileFrame.Width, followFrame.Width);
        Assert.Equal(tileFrame.Height, followFrame.Height);
        Assert.Equal(tileFrame.Stride, followFrame.Stride);
        Assert.Equal(tileFrame.FourCC, followFrame.FourCC);
        Assert.Equal(0x11, followFrame.Pixels.Span[0]);
        Assert.Equal(0x11, tileFrame.Pixels.Span[0]);

        // One take consumes the bounded slot; the next call is a missing frame, not a replay.
        Assert.Null(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void The_tap_keeps_only_the_latest_frame_and_counts_the_replaced_one()
    {
        using var tap = new PreviewFrameTap("cam-1");
        using var first = Frame(0x22);
        using var second = Frame(0x33);

        tap.Publish(first);
        tap.Publish(second);

        using var taken = Assert.IsType<PreviewFrame>(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));
        Assert.Equal(0x33, taken.Pixels.Span[0]);
        Assert.Equal(2, tap.PublishedFrames);
        Assert.Equal(1, tap.ReplacedFrames);
    }

    [Fact]
    public void A_frame_older_than_the_max_age_is_no_frame_and_is_discarded()
    {
        using var tap = new PreviewFrameTap("cam-1");
        var staleArrival = Stopwatch.GetTimestamp() - (long)(TimeSpan.FromSeconds(5).TotalSeconds * Stopwatch.Frequency);
        using var stale = Frame(0x44, staleArrival);

        tap.Publish(stale);

        Assert.Null(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));
        Assert.Null(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Waiting_for_the_latest_frame_wakes_on_publish_and_returns_null_when_cancelled()
    {
        using var tap = new PreviewFrameTap("cam-1");
        var waiter = tap.WaitForLatestAsync(Timeout.InfiniteTimeSpan, CancellationToken.None);
        using var frame = Frame(0x55);
        tap.Publish(frame);

        using var taken = await waiter.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(taken);
        Assert.Equal(0x55, taken!.Pixels.Span[0]);

        using var cts = new CancellationTokenSource();
        var cancelled = tap.WaitForLatestAsync(Timeout.InfiniteTimeSpan, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
    }

    [Fact]
    public void Freshness_tracks_the_last_published_frame_without_consuming_the_slot()
    {
        var clock = new ManualClock();
        using var tap = new PreviewFrameTap("cam-1", clock);
        Assert.False(tap.HasFreshFrame(TimeSpan.FromSeconds(2)));

        using (var frame = Frame(0x77, clock.GetTimestamp()))
        {
            tap.Publish(frame);
        }

        Assert.True(tap.HasFreshFrame(TimeSpan.FromSeconds(2)));

        // Taking the frame for perception does not make the tap look non-receiving: the last
        // published frame's arrival is what the Follow start prerequisite checks.
        using (var taken = tap.TryTakeLatest(TimeSpan.FromSeconds(2)))
        {
            Assert.NotNull(taken);
        }

        Assert.True(tap.HasFreshFrame(TimeSpan.FromSeconds(2)));

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(tap.HasFreshFrame(TimeSpan.FromSeconds(2)));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(tap.HasFreshFrame(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void Disposing_the_tap_returns_its_latest_frame_and_refuses_new_ones()
    {
        using var tap = new PreviewFrameTap("cam-1");
        using var frame = Frame(0x66);
        tap.Publish(frame);

        tap.Dispose();

        Assert.Null(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));
        Assert.Throws<ObjectDisposedException>(() => tap.Publish(frame));
    }

    [Fact]
    public unsafe void The_receivers_copy_feeds_the_tap_and_still_returns_the_tile_frame()
    {
        using var tap = new PreviewFrameTap("cam-1");
        var source = new NdiPreviewSource(
            "cam-1", "Cam-1", "CAM-1", 0, runtime: null, preflight: () => null,
            new RecordingLog(), tap);
        var pixels = new byte[Stride * Height];
        pixels.AsSpan().Fill(0x77);
        var now = Stopwatch.GetTimestamp();

        fixed (byte* start = pixels)
        {
            var video = new NdiVideoFrame
            {
                Xres = Width,
                Yres = Height,
                FourCC = (int)NdiFourCC.Bgra,
                Data = (IntPtr)start,
                LineStride = Stride,
            };

            using var tileFrame = Assert.IsType<PreviewFrame>(source.Copy(video, now));
            using var followFrame = Assert.IsType<PreviewFrame>(tap.TryTakeLatest(TimeSpan.FromSeconds(2)));

            Assert.NotSame(tileFrame, followFrame);
            Assert.Equal(0x77, tileFrame.Pixels.Span[0]);
            Assert.Equal(0x77, followFrame.Pixels.Span[0]);
            Assert.Equal(now, tileFrame.ArrivalTicks);
            Assert.Equal(now, followFrame.ArrivalTicks);
        }
    }

    [Fact]
    public void The_engine_exposes_one_tap_per_camera_and_it_is_the_source_tap()
    {
        using var directory = new TempDirectory();
        using var engine = PreviewEngine.Open(
            [new CameraConfig("cam-1", "Cam-1", "BirdDog X4 Ultra", "192.168.10.183", CameraKind.Ptz, 1, "CAM-1")],
            new PreviewsConfig(0),
            new RecordingLog(),
            new NdiRuntimeOptions(SearchDirectories: [directory.Path]));

        var tap = engine.FrameTap("cam-1");
        var source = Assert.IsAssignableFrom<NdiPreviewSource>(engine.CreateSource("cam-1"));

        Assert.Same(tap, engine.FrameTap("cam-1"));
        Assert.Same(tap, source.Tap);
        Assert.Same(source, engine.CreateSource("cam-1"));

        var error = Assert.Throws<ArgumentException>(() => engine.FrameTap("cam-9"));
        Assert.Contains("cam-9", error.Message);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ShoresVid.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
