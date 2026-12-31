using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Follow;

/// <summary>
/// A dependency-free 3x4 spatial HSV torso histogram used as the identity appearance
/// tie-breaker. The crop is the upper 60% of the person box, clipped to the Preview frame and
/// split into 3 columns by 4 rows; every cell carries an L1-normalised H/S/V histogram, each cell
/// weighted equally. <see cref="DistanceTo"/> is the Bhattacharyya distance 1 - sum(sqrt(p*q))
/// on 0..1: 0 for identical torsos, 1 for disjoint colours.
/// </summary>
public sealed class SpatialHsvHistogram
{
    private readonly double[] _bins;

    private SpatialHsvHistogram(double[] bins)
    {
        _bins = bins;
    }

    public int BinCount => _bins.Length;

    /// <summary>Read-only view of the normalised bins, for diagnostics and tests.</summary>
    public ReadOnlySpan<double> Values => _bins;

    /// <summary>
    /// Computes the histogram for <paramref name="box"/> from a 640x360-style BGRA/BGRX frame.
    /// Returns null when the crop is too small or the buffer/stride is unusable, so the tracker
    /// falls back to the motion gate rather than guessing from garbage pixels.
    /// </summary>
    public static SpatialHsvHistogram? Compute(
        ReadOnlySpan<byte> frame,
        int stride,
        int frameWidth,
        int frameHeight,
        PersonBox box,
        TrackerOptions? options = null)
    {
        var o = options ?? TrackerOptions.Default;
        if (frameWidth <= 0 || frameHeight <= 0 || stride < frameWidth * 4 || stride <= 0)
            return null;
        if (frame.Length < stride * frameHeight)
            return null;

        var columns = o.HistogramGridColumns;
        var rows = o.HistogramGridRows;
        if (columns <= 0 || rows <= 0 ||
            o.HistogramHueBins <= 0 || o.HistogramSaturationBins <= 0 || o.HistogramValueBins <= 0)
            return null;

        if (!double.IsFinite(box.Left) || !double.IsFinite(box.Top) ||
            !double.IsFinite(box.Right) || !double.IsFinite(box.Bottom) ||
            box.Width <= 0 || box.Height <= 0)
            return null;

        var torsoFraction = Math.Clamp(o.HistogramTorsoHeightFraction, 0.01, 1.0);
        var left = Math.Clamp((int)Math.Floor(box.Left), 0, frameWidth);
        var right = Math.Clamp((int)Math.Ceiling(box.Right), 0, frameWidth);
        var top = Math.Clamp((int)Math.Floor(box.Top), 0, frameHeight);
        var torsoBottom = box.Top + torsoFraction * box.Height;
        var bottom = Math.Clamp((int)Math.Ceiling(torsoBottom), 0, frameHeight);

        var cropWidth = right - left;
        var cropHeight = bottom - top;
        if (cropWidth < o.HistogramMinCropWidthPixels ||
            cropHeight < o.HistogramMinCropHeightPixels)
            return null;

        var binsPerCell = o.HistogramHueBins * o.HistogramSaturationBins * o.HistogramValueBins;
        var cellCount = columns * rows;
        var counts = new double[cellCount * binsPerCell];
        var cellTotals = new double[cellCount];

        for (var y = top; y < bottom; y++)
        {
            var row = Math.Clamp((y - top) * rows / cropHeight, 0, rows - 1);
            var rowOffset = y * stride;

            for (var x = left; x < right; x++)
            {
                var col = Math.Clamp((x - left) * columns / cropWidth, 0, columns - 1);
                var cell = row * columns + col;
                var offset = rowOffset + x * 4;
                var b = frame[offset] / 255.0;
                var g = frame[offset + 1] / 255.0;
                var r = frame[offset + 2] / 255.0;

                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                var delta = max - min;

                var hue = 0.0;
                if (delta > 0)
                {
                    if (max == r)
                        hue = 60.0 * (((g - b) / delta) % 6.0);
                    else if (max == g)
                        hue = 60.0 * ((b - r) / delta + 2.0);
                    else
                        hue = 60.0 * ((r - g) / delta + 4.0);
                    if (hue < 0) hue += 360.0;
                }

                var saturation = max <= 0 ? 0.0 : delta / max;
                var value = max;

                var hBin = Math.Clamp((int)(hue / 360.0 * o.HistogramHueBins), 0, o.HistogramHueBins - 1);
                var sBin = Math.Clamp((int)(saturation * o.HistogramSaturationBins), 0, o.HistogramSaturationBins - 1);
                var vBin = Math.Clamp((int)(value * o.HistogramValueBins), 0, o.HistogramValueBins - 1);

                var bin = cell * binsPerCell +
                          (hBin * o.HistogramSaturationBins + sBin) * o.HistogramValueBins + vBin;
                counts[bin] += 1.0;
                cellTotals[cell] += 1.0;
            }
        }

        for (var cell = 0; cell < cellCount; cell++)
        {
            var total = cellTotals[cell];
            if (total <= 0)
                continue;

            var divisor = total * cellCount;
            var start = cell * binsPerCell;
            for (var i = 0; i < binsPerCell; i++)
                counts[start + i] /= divisor;
        }

        return new SpatialHsvHistogram(counts);
    }

    /// <summary>Bhattacharyya distance 1 - sum(sqrt(p*q)) on 0..1.</summary>
    public double DistanceTo(SpatialHsvHistogram other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other._bins.Length != _bins.Length)
            throw new ArgumentException("Histograms were computed with different grid/bin options.", nameof(other));

        var coefficient = 0.0;
        for (var i = 0; i < _bins.Length; i++)
        {
            coefficient += Math.Sqrt(_bins[i] * other._bins[i]);
        }

        return Math.Clamp(1.0 - coefficient, 0.0, 1.0);
    }

    internal SpatialHsvHistogram BlendWith(SpatialHsvHistogram newer, double weight)
    {
        var clamped = Math.Clamp(weight, 0.0, 1.0);
        var blended = new double[_bins.Length];
        for (var i = 0; i < _bins.Length; i++)
        {
            blended[i] = (1.0 - clamped) * _bins[i] + clamped * newer._bins[i];
        }

        return new SpatialHsvHistogram(blended);
    }
}
