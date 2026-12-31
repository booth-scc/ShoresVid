namespace ShoresVid.Core.Follow;

/// <summary>One measured or declared horizontal field of view at a zoom position.</summary>
public sealed record HfovSample(double Position, double Hfov);

/// <summary>
/// The zoom lens: the mechanical position range and the HFOV curve. Interpolation is linear in zoom
/// position; the calibration file's table is expected to be dense enough that a curve fit buys
/// nothing.
///
/// Which end of 0..max is wide is **not** documented (research §4.2, OUTSTANDING), so the table's
/// direction is only known when <see cref="WideEnd"/> was observed or inferred from an ADR 0005
/// declared estimate (which marks the geometry estimated). Interpolation does not care, but the
/// clamps do, and a drive path must refuse a lens whose direction is unknown rather than guess that
/// position 0 is wide.
/// </summary>
public sealed record ZoomCalibration(double? MaxPosition, IReadOnlyList<HfovSample> HfovDegrees)
{
    /// <summary>
    /// The vendor's mechanical zoom maximum (research §1.2/§4.2, and the calibration tool's
    /// <c>ViscaCommands.ZoomPositionMax</c>). A calibration whose <see cref="MaxPosition"/> is outside
    /// <c>(0, this]</c> cannot be driven.
    /// </summary>
    public const double MechanicalMaxPosition = 0x4000;

    /// <summary>Resting zoom position at the start of the calibration run; null when not recorded.</summary>
    public int? HomePosition { get; init; }

    /// <summary>"low" or "high": which end of 0..max is wide, once observed or assumed by ADR 0005.</summary>
    public string? WideEnd { get; init; }

    /// <summary>
    /// Set when <see cref="HfovDegrees"/> is a declared vendor-derived estimate rather than a
    /// measurement. The curve and its direction assumption are usable, but the camera is flagged as
    /// estimated (ADR 0005).
    /// </summary>
    public string? HfovEstimateSource { get; init; }

    /// <summary>True when <see cref="HfovDegrees"/> came from the declared estimate, not a measurement.</summary>
    public bool HfovIsEstimated { get; init; }

    /// <summary>True when the direction of the zoom axis is known (observed or assumed and flagged).</summary>
    public bool IsDirectionKnown => WideEnd is "low" or "high";

    /// <summary>The mechanical position of the wide end. Throws when the direction is unknown.</summary>
    public double WidePosition => WideEnd switch
    {
        "low" => 0,
        "high" => RequireMaxPosition(),
        _ => throw new InvalidOperationException(
            "zoom.wideEnd was never observed, so the zoom axis direction is unknown (research §4.2)."),
    };

    /// <summary>The mechanical position of the tele end. Throws when the direction is unknown.</summary>
    public double TelePosition => WideEnd switch
    {
        "low" => RequireMaxPosition(),
        "high" => 0,
        _ => throw new InvalidOperationException(
            "zoom.wideEnd was never observed, so the zoom axis direction is unknown (research §4.2)."),
    };

    public double HfovAt(double position)
    {
        if (HfovDegrees.Count == 0)
            throw new InvalidOperationException("Zoom calibration has no HFOV samples.");

        var max = RequireMaxPosition();
        var p = Math.Clamp(position, 0, max);
        var samples = HfovDegrees;

        if (samples.Count == 1 || p <= samples[0].Position) return samples[0].Hfov;
        if (p >= samples[^1].Position) return samples[^1].Hfov;

        for (var index = 1; index < samples.Count; index++)
        {
            if (p > samples[index].Position) continue;
            var a = samples[index - 1];
            var b = samples[index];
            var span = b.Position - a.Position;
            var t = span <= 0 ? 0 : (p - a.Position) / span;
            return a.Hfov + (b.Hfov - a.Hfov) * t;
        }

        return samples[^1].Hfov;
    }

    /// <summary>
    /// Zoom position that yields <paramref name="hfov"/>. Works in either direction of the axis;
    /// beyond the table it clamps to the widest or narrowest position, chosen with
    /// <see cref="WideEnd"/> rather than assuming that position 0 is wide.
    /// </summary>
    public double PositionForHfov(double hfov)
    {
        var samples = HfovDegrees;
        if (samples.Count == 0)
            throw new InvalidOperationException("Zoom calibration has no HFOV samples.");
        if (!IsDirectionKnown)
            throw new InvalidOperationException(
                "zoom.wideEnd was never observed, so asking which zoom position gives a field of " +
                "view would be a guess (research §4.2).");
        _ = RequireMaxPosition();
        if (samples.Count == 1)
            return samples[0].Position;

        for (var index = 1; index < samples.Count; index++)
        {
            var a = samples[index - 1];
            var b = samples[index];
            var low = Math.Min(a.Hfov, b.Hfov);
            var high = Math.Max(a.Hfov, b.Hfov);
            if (hfov < low || hfov > high) continue;

            var span = a.Hfov - b.Hfov;
            var t = span == 0 ? 0 : (a.Hfov - hfov) / span;
            return a.Position + (b.Position - a.Position) * t;
        }

        // Outside the table: clamp to the end that is actually widest/narrowest.
        var widest = samples.MaxBy(sample => sample.Hfov)!;
        if (hfov >= widest.Hfov) return widest.Position;

        var narrowest = samples.MinBy(sample => sample.Hfov)!;
        return narrowest.Position;
    }

    /// <summary>
    /// Focal-length ratio implied by the HFOV table: 20x for the reference 58-degree-to-tele lens;
    /// a sanity check on a calibration table, not a substitute for it.
    /// </summary>
    public double OpticalZoomApproximation
    {
        get
        {
            if (HfovDegrees.Count == 0)
                throw new InvalidOperationException("Zoom calibration has no HFOV samples.");

            var widest = HfovDegrees.MaxBy(sample => sample.Hfov)!.Hfov * Math.PI / 180;
            var narrowest = HfovDegrees.MinBy(sample => sample.Hfov)!.Hfov * Math.PI / 180;
            return Math.Tan(widest / 2) / Math.Tan(narrowest / 2);
        }
    }

    private double RequireMaxPosition() => MaxPosition is { } max && max > 0
        ? max
        : throw new InvalidOperationException(
            "zoom.maxPosition is not measured, so the zoom lens range is unknown.");
}
