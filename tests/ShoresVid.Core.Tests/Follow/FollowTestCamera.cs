using ShoresVid.Core.Follow;

namespace ShoresVid.Core.Tests.Follow;

/// <summary>
/// Controllers under test on a complete, explicitly built calibration: no reference placeholders,
/// wide at position 0, 14.4 counts/degree and the prototype's 60/6 and 40/4 speed range.
/// </summary>
internal static class FollowTestCamera
{
    public const double DefaultCountsPerDegree = 14.4;
    public const double MaxZoomPosition = 16384;

    public static CameraSetup Setup(
        double panMinDegrees = -170,
        double panMaxDegrees = 170,
        double tiltMinDegrees = -30,
        double tiltMaxDegrees = 90,
        bool inverted = false,
        TimeSpan? commandToMotion = null,
        double panSpeedWide = 60,
        double panSpeedTele = 6,
        double tiltSpeedWide = 40,
        double tiltSpeedTele = 4,
        double hfovWide = 60,
        double hfovTele = 3.5,
        string wideEnd = "low",
        string? positionSpace = "signed",
        int homePan = 0,
        int homeTilt = 0,
        double countsPerDegree = DefaultCountsPerDegree)
    {
        var wideIsLow = wideEnd == "low";
        var hfovSamples = wideIsLow
            ? new[] { new HfovSample(0, hfovWide), new HfovSample(MaxZoomPosition, hfovTele) }
            : new[] { new HfovSample(0, hfovTele), new HfovSample(MaxZoomPosition, hfovWide) };
        var camera = new CameraCalibration(
            Id: "test-camera",
            Model: "Test Camera",
            Ip: null,
            Mount: new CameraMount("test mount", inverted, homePan, homeTilt)
            {
                PositionSpace = positionSpace,
            },
            Pan: new AxisCalibration(
                countsPerDegree,
                homePan + panMinDegrees * countsPerDegree,
                homePan + panMaxDegrees * countsPerDegree),
            Tilt: new AxisCalibration(
                countsPerDegree,
                homeTilt + tiltMinDegrees * countsPerDegree,
                homeTilt + tiltMaxDegrees * countsPerDegree),
            Zoom: new ZoomCalibration(MaxZoomPosition, hfovSamples)
            {
                WideEnd = wideEnd,
            },
            Speed: new SpeedCalibration(panSpeedWide, panSpeedTele, tiltSpeedWide, tiltSpeedTele),
            Latency: new LatencyCalibration(commandToMotion, 0));

        return CameraSetup.FromCalibration(camera);
    }

    /// <summary>A complete camera with explicit counts, for position-space and inversion tests.</summary>
    public static CameraCalibration Calibration(
        string? space = "signed",
        int homePan = 0,
        int minPan = -2448,
        int maxPan = 2448,
        int homeTilt = 0,
        int minTilt = -432,
        int maxTilt = 1296,
        bool inverted = false,
        double countsPerDegree = 192.75,
        bool wideAtHigh = false)
    {
        var samples = wideAtHigh
            ? new[] { new HfovSample(0, 3.5), new HfovSample(MaxZoomPosition, 60) }
            : new[] { new HfovSample(0, 60), new HfovSample(MaxZoomPosition, 3.5) };

        return new CameraCalibration(
            Id: "cam-1",
            Model: "BirdDog X4 Ultra",
            Ip: "192.168.10.183",
            Mount: new CameraMount("back left", inverted, homePan, homeTilt)
            {
                PositionSpace = space,
            },
            Pan: new AxisCalibration(countsPerDegree, minPan, maxPan),
            Tilt: new AxisCalibration(countsPerDegree, minTilt, maxTilt),
            Zoom: new ZoomCalibration(MaxZoomPosition, samples)
            {
                WideEnd = wideAtHigh ? "high" : "low",
            },
            Speed: new SpeedCalibration(80, 1.7, 60, 1.7),
            Latency: new LatencyCalibration(TimeSpan.FromMilliseconds(180), 2))
        {
            Fixed = false,
            Status = "calibrated",
        };
    }

    /// <summary>
    /// The standard rule for controller tests: a 100 px person is exactly the wanted shot size, so
    /// the zoom loop is at rest and the pan/tilt behaviour is isolated.
    /// </summary>
    public static FramingRule Rule() => FramingRule.Default with
    {
        ShotScale = 100.0 / PreviewGeometry.DefaultHeight,
        LeadRoomFraction = 0,
        DeadZoneWidthFraction = 0.14,
        DeadZoneHeightFraction = 0.20,
        EasingRatePerSecond = 3.0,
    };

    public static ControllerOptions Options(TimeSpan? predictionHorizon = null) => new()
    {
        PredictionHorizon = predictionHorizon,
    };

    /// <summary>A standing adult at 10 m: ~100 px tall and ~35 px wide on the 640x360 Proxy.</summary>
    public static TargetObservation Standing(double centreX = 320) =>
        new(centreX, TopY: 110, BottomY: 210);
}
