namespace ShoresVid.FramingController.Calibration;

/// <summary>One measured horizontal field of view at a zoom position.</summary>
public sealed record HfovSample(double Position, double Hfov);

/// <summary>
/// The zoom lens: the mechanical position range and the measured HFOV curve.
/// Interpolation is linear in zoom position; the calibration ticket's table is
/// expected to be dense enough (wide, mid, tele and the two waist-shot positions)
/// that a curve fit buys nothing.
/// </summary>
public sealed record ZoomCalibration(double MaxPosition, IReadOnlyList<HfovSample> HfovDegrees)
{
    /// <summary>Resting zoom position at the start of the calibration run; null when not recorded.</summary>
    public int? HomePosition { get; init; }

    /// <summary>"low" or "high": which end of 0..max is wide, once observed.</summary>
    public string? WideEnd { get; init; }

    public double HfovAt(double position)
    {
        if (HfovDegrees.Count == 0)
            throw new InvalidOperationException("Zoom calibration has no HFOV samples.");

        var p = Math.Clamp(position, 0, MaxPosition);
        var samples = HfovDegrees;

        if (samples.Count == 1 || p <= samples[0].Position) return samples[0].Hfov;
        if (p >= samples[^1].Position) return samples[^1].Hfov;

        for (var i = 1; i < samples.Count; i++)
        {
            if (p > samples[i].Position) continue;
            var a = samples[i - 1];
            var b = samples[i];
            var span = b.Position - a.Position;
            var t = span <= 0 ? 0 : (p - a.Position) / span;
            return a.Hfov + (b.Hfov - a.Hfov) * t;
        }

        return samples[^1].Hfov;
    }

    /// <summary>Zoom position that yields <paramref name="hfov"/>, clamped to the mechanical range.</summary>
    public double PositionForHfov(double hfov)
    {
        var samples = HfovDegrees;
        if (samples.Count == 0)
            throw new InvalidOperationException("Zoom calibration has no HFOV samples.");

        if (samples.Count == 1 || hfov >= samples[0].Hfov) return 0;
        if (hfov <= samples[^1].Hfov) return MaxPosition;

        for (var i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            if (hfov > a.Hfov || hfov < b.Hfov) continue;
            var span = a.Hfov - b.Hfov;
            var t = span <= 0 ? 0 : (a.Hfov - hfov) / span;
            return a.Position + (b.Position - a.Position) * t;
        }

        return MaxPosition;
    }

    /// <summary>
    /// Focal-length ratio implied by the HFOV table. 20x for the reference 58-deg-to-tele
    /// lens; a sanity check on a calibration table, not a substitute for it.
    /// </summary>
    public double OpticalZoomApproximation
    {
        get
        {
            var wide = HfovDegrees[0].Hfov * Math.PI / 180;
            var tele = HfovDegrees[^1].Hfov * Math.PI / 180;
            return Math.Tan(wide / 2) / Math.Tan(tele / 2);
        }
    }
}
