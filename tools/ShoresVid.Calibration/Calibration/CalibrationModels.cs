namespace ShoresVid.Calibration.Calibration;

/// <summary>
/// The calibration contract shared with the app (ticket #4). Keep these key names stable; extra
/// fields are for the run's provenance and may be ignored by a consumer.
/// </summary>
public sealed class CalibrationFile
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>ISO-8601 timestamp of the last measurement run; null until a camera is measured.</summary>
    public string? MeasuredAt { get; set; }

    public string? Tool { get; set; } = "tools/ShoresVid.Calibration";

    public string? Notes { get; set; }

    public List<CameraCalibration> Cameras { get; set; } = [];
}

public sealed class CameraCalibration
{
    public string Id { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string Ip { get; set; } = string.Empty;

    /// <summary>True for the Maki: a fixed box camera with no pan, tilt or zoom to calibrate.</summary>
    public bool Fixed { get; set; }

    /// <summary>uncalibrated | partial | calibrated | fixed.</summary>
    public string Status { get; set; } = "uncalibrated";

    public string? Notes { get; set; }

    public MountCalibration Mount { get; set; } = new();

    public AxisCalibration Pan { get; set; } = new();

    public AxisCalibration Tilt { get; set; } = new();

    public ZoomCalibration Zoom { get; set; } = new();

    public SpeedCalibration Speed { get; set; } = new();

    /// <summary>A declared speed cap used when <see cref="Speed"/> was not measured (ADR 0005).</summary>
    public SpeedEstimateCalibration? SpeedEstimate { get; set; }

    public LatencyCalibration LatencyMs { get; set; } = new();

    /// <summary>Documented reference numbers. These are defaults, never measurements.</summary>
    public ReferenceDefaults? ReferenceDefaults { get; set; }
}

public sealed class MountCalibration
{
    public string? Position { get; set; }

    public bool? Inverted { get; set; }

    /// <summary>"signed" (zero is centre) or "unsigned" (0x8000 is centre); how to read the counts.</summary>
    public string? PositionSpace { get; set; }

    public int? HomePanCounts { get; set; }

    public int? HomeTiltCounts { get; set; }
}

public sealed class AxisCalibration
{
    public double? CountsPerDegree { get; set; }

    public int? MinCounts { get; set; }

    public int? MaxCounts { get; set; }

    public bool? LinearAtExtremes { get; set; }

    // Provenance, not part of the minimal contract.
    public string? Derivation { get; set; }

    public double? MaxResidualDegrees { get; set; }

    public int? Samples { get; set; }
}

public sealed class ZoomCalibration
{
    public int? MaxPosition { get; set; }

    /// <summary>The measured zoom → HFOV table. Empty until the operator session runs.</summary>
    public List<HfovSample> HfovDegrees { get; set; } = [];

    /// <summary>
    /// A vendor-derived zoom → HFOV curve used when <see cref="HfovDegrees"/> is empty (ADR 0005).
    /// It is never a measurement and must stay in this separate field so a real table can replace it
    /// without touching the app.
    /// </summary>
    public List<HfovSample> HfovEstimateDegrees { get; set; } = [];

    public string? HfovEstimateSource { get; set; }

    public int? HomePosition { get; set; }

    /// <summary>"low" or "high": which end of 0..max is wide, once observed.</summary>
    public string? WideEnd { get; set; }
}

public sealed class HfovSample
{
    public int Position { get; set; }

    public double Hfov { get; set; }
}

public sealed class SpeedCalibration
{
    public double? PanDegPerSecondWide { get; set; }

    public double? PanDegPerSecondTele { get; set; }

    public double? TiltDegPerSecondWide { get; set; }

    public double? TiltDegPerSecondTele { get; set; }

    public string? Method { get; set; }

    public int? SpeedCode { get; set; }
}

public sealed class SpeedEstimateCalibration
{
    public double? PanDegPerSecondWide { get; set; }

    public double? PanDegPerSecondTele { get; set; }

    public double? TiltDegPerSecondWide { get; set; }

    public double? TiltDegPerSecondTele { get; set; }

    public string? Source { get; set; }

    public int? SpeedCode { get; set; }
}

public sealed class LatencyCalibration
{
    /// <summary>
    /// Command to first observed motion, in milliseconds. **Null until an optical measurement
    /// exists** (LED in frame + 240 fps phone, research §7.1B). Position polling cannot produce
    /// this number: it measures the poll, not the servo.
    /// </summary>
    public double? CommandToMotion { get; set; }

    /// <summary>
    /// A *lower bound* on command-to-motion from polling the position inquiry every
    /// <see cref="PositionPollIntervalMs"/>. Resolution is one poll interval plus the inquiry round
    /// trip, so it is never written into <see cref="CommandToMotion"/>.
    /// </summary>
    public double? PositionPollLowerBoundMs { get; set; }

    /// <summary>Worst absolute position error after a commanded move, in VISCA counts.</summary>
    public double? AbsolutePositionAccuracyCounts { get; set; }

    public double? CommandToAck { get; set; }

    public string? CommandToMotionMethod { get; set; }

    public double? PositionPollIntervalMs { get; set; }

    public double? AbsolutePositionAccuracyMeanCounts { get; set; }

    public int? AbsolutePositionAccuracySamples { get; set; }
}

public sealed class ReferenceDefaults
{
    public string Note { get; set; } =
        "Documented/vendor reference values only; none of these are measurements. " +
        "Measured fields above are null until a powered run replaces them.";

    public double? PanMechanicalRangeDegrees { get; set; } = 340;

    public double? TiltMechanicalRangeDegrees { get; set; } = 120;

    public int? ZoomMaxPosition { get; set; } = 0x4000;

    public double? HfovWideDegrees { get; set; } = 60;

    public double? HfovTeleDegrees { get; set; } = 3.5;

    public double? CountsPerDegreeFull16Bit { get; set; } = 192.75;

    public double? CountsPerDegreeSony160 { get; set; } = 160;
}
