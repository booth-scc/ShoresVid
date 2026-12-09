using ShoresVid.FramingController;

namespace ShoresVid.FramingController.Overlay.Picture;

/// <summary>
/// The offline picture: a 640x360 BGRA frame with a drawn figure walking a scripted path,
/// projected through the same lens geometry the controller uses. There is no camera and no
/// NDI here, and the header says so. It exposes the ground truth box as
/// <see cref="Observe"/>, which stands in for the perception stack: this prototype is
/// judging the controller, not detection (ticket #3 measured that separately).
/// </summary>
public sealed class SyntheticPictureSource : IPictureSource
{
    public const int FrameWidth = 640;
    public const int FrameHeight = 360;

    private readonly CameraSetup _setup;
    private readonly BgraCanvas _canvas = new(FrameWidth, FrameHeight);
    private readonly Random _jitter = new(1234);

    private PreviewFrame? _latest;
    private long _sequence;
    private double _seconds;

    public SyntheticPictureSource(CameraSetup setup) => _setup = setup;

    public string Name => "Synthetic walking speaker (no camera, no NDI)";
    public int Width => FrameWidth;
    public int Height => FrameHeight;

    /// <summary>Set by the controller each tick; the next frame is rendered through it.</summary>
    public CameraPose Camera { get; set; } = CameraPose.Origin;

    public bool SpeakerVisible { get; set; } = true;

    /// <summary>Detection noise in pixels, for the dead-zone demonstration. 0 = perfect.</summary>
    public double PoseJitterPixels { get; set; }

    public SpeakerState Speaker { get; private set; } = SpeakerScenario.Sample(0);
    public string Phase => Speaker.Phase;
    public double TrueAzimuthDegrees => Speaker.AzimuthDegrees;
    public double Seconds => _seconds;

    public PreviewFrame? TryGetLatestFrame() => _latest;

    /// <summary>Advance the scenario clock and render one frame at the current camera pose.</summary>
    public void Advance(TimeSpan now)
    {
        _seconds = now.TotalSeconds;
        Speaker = SpeakerScenario.Sample(_seconds);
        Render();
        _latest = new PreviewFrame(_canvas.Pixels, FrameWidth, FrameHeight, _canvas.Stride, now, ++_sequence);
    }

    /// <summary>
    /// Ground-truth person box, in preview pixels, with optional jitter. Null when the
    /// speaker is hidden or entirely outside the frame: the tracker would report nothing,
    /// and the controller must hold.
    /// </summary>
    public TargetObservation? Observe()
    {
        if (!SpeakerVisible) return null;

        var (x, eyeY, height) = Project(Speaker);
        if (eyeY + 0.9 * height < 0 || eyeY - 0.1 * height > FrameHeight ||
            x < -0.75 * FrameWidth || x > 1.75 * FrameWidth)
            return null;

        var jitterX = 0.0;
        var jitterY = 0.0;
        if (PoseJitterPixels > 0)
        {
            jitterX = (_jitter.NextDouble() * 2 - 1) * PoseJitterPixels;
            jitterY = (_jitter.NextDouble() * 2 - 1) * PoseJitterPixels;
        }

        var top = eyeY - 0.1 * height + jitterY;
        return new TargetObservation(
            CentreX: x + jitterX,
            TopY: top,
            BottomY: top + height,
            EyeY: eyeY + jitterY);
    }

    /// <summary>The pose that frames the scripted speaker at the rule's shot size and eye line.</summary>
    public static CameraPose SettledPose(CameraSetup setup, FramingRule rule)
    {
        var wantedHeightPixels = Math.Max(1, rule.ShotScale * FrameHeight);
        var hfov = SpeakerScenario.BodyHeightDegrees * FrameWidth / wantedHeightPixels;
        var zoom = setup.Lens.PositionForHfov(hfov);
        var degreesPerPixel = setup.Lens.HfovAt(zoom) / FrameWidth;
        var tilt = SpeakerScenario.EyeElevationDegrees
                   - (FrameHeight / 2.0 - rule.EyeLineFraction * FrameHeight) * degreesPerPixel;

        return new CameraPose(0, Math.Clamp(tilt, setup.TiltMinDegrees, setup.TiltMaxDegrees), zoom);
    }

    private (double X, double EyeY, double HeightPixels) Project(SpeakerState speaker)
    {
        var degreesPerPixel = _setup.Lens.HfovAt(Camera.ZoomPosition) / FrameWidth;
        var x = FrameWidth / 2.0 + (speaker.AzimuthDegrees - Camera.PanDegrees) / degreesPerPixel;
        var eyeY = FrameHeight / 2.0 - (SpeakerScenario.EyeElevationDegrees - Camera.TiltDegrees) / degreesPerPixel;
        var height = SpeakerScenario.BodyHeightDegrees / degreesPerPixel;
        return (x, eyeY, height);
    }

    private (double X, double Y) ProjectPoint(double panDegrees, double elevationDegrees)
    {
        var degreesPerPixel = _setup.Lens.HfovAt(Camera.ZoomPosition) / FrameWidth;
        return (
            FrameWidth / 2.0 + (panDegrees - Camera.PanDegrees) / degreesPerPixel,
            FrameHeight / 2.0 - (elevationDegrees - Camera.TiltDegrees) / degreesPerPixel);
    }

    private void Render()
    {
        var backdrop = new[] { -44.0, -30.0, -16.0, 16.0, 30.0, 44.0 };

        _canvas.FillVerticalGradient(new BgraCanvas.Rgb(26, 30, 40), new BgraCanvas.Rgb(12, 14, 19));

        // Set pieces: a back wall with a few vertical panels, so camera motion is visible
        // even while the tracked figure is held near centre.
        var degreesPerPixel = _setup.Lens.HfovAt(Camera.ZoomPosition) / FrameWidth;
        var panelWidth = Math.Max(2, 0.9 / degreesPerPixel);
        foreach (var pan in backdrop)
        {
            var (x, _) = ProjectPoint(pan, 0);
            _canvas.FillRect(x - panelWidth / 2, 0, panelWidth, FrameHeight, new BgraCanvas.Rgb(40, 47, 62));
        }

        var lightPanel = ProjectPoint(-30, 0);
        _canvas.FillRect(lightPanel.X - panelWidth / 4, 0, panelWidth / 2, FrameHeight, new BgraCanvas.Rgb(52, 62, 82));

        var (_, floorY) = ProjectPoint(0, -10.1);
        _canvas.FillRect(0, floorY, FrameWidth, FrameHeight - floorY, new BgraCanvas.Rgb(31, 27, 26));

        DrawSpeaker(degreesPerPixel);
    }

    private void DrawSpeaker(double degreesPerPixel)
    {
        var (x, eyeY, height) = Project(Speaker);
        if (height < 5) return;

        var top = eyeY - 0.1 * height;
        var bottom = top + height;
        var shoulderWidth = SpeakerScenario.BodyWidthDegrees / degreesPerPixel;

        var jacket = new BgraCanvas.Rgb(58, 104, 196);
        var jacketShade = new BgraCanvas.Rgb(44, 82, 158);
        var trousers = new BgraCanvas.Rgb(38, 42, 56);
        var skin = new BgraCanvas.Rgb(206, 164, 132);
        var hair = new BgraCanvas.Rgb(38, 28, 24);

        // Shadow on the floor.
        _canvas.FillEllipse(x, bottom, shoulderWidth * 0.55, Math.Max(1.5, height * 0.018), new BgraCanvas.Rgb(18, 16, 15));

        var legTop = top + 0.53 * height;
        var legWidth = 0.11 * height;
        _canvas.FillRect(x - 0.23 * height, legTop, legWidth, bottom - legTop, trousers);
        _canvas.FillRect(x + 0.12 * height, legTop, legWidth, bottom - legTop, trousers);

        var armWidth = 0.055 * height;
        _canvas.FillRect(x - shoulderWidth / 2 - armWidth, top + 0.20 * height, armWidth, 0.34 * height, jacketShade);
        _canvas.FillRect(x + shoulderWidth / 2, top + 0.20 * height, armWidth, 0.34 * height, jacketShade);

        // Torso: shoulders at the top, tapering to the waist.
        _canvas.FillTaper(
            top + 0.16 * height,
            top + 0.57 * height,
            x - shoulderWidth / 2, x + shoulderWidth / 2,
            x - 0.17 * height, x + 0.17 * height,
            jacket);

        var neckWidth = 0.07 * height;
        _canvas.FillRect(x - neckWidth / 2, top + 0.13 * height, neckWidth, 0.04 * height, skin);

        _canvas.FillEllipse(x, top + 0.10 * height, 0.085 * height, 0.095 * height, skin);
        _canvas.FillEllipse(x, top + 0.07 * height, 0.075 * height, 0.050 * height, hair);
    }
}
