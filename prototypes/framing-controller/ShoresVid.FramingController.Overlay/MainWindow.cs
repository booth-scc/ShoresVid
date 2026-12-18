using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShoresVid.FramingController;
using ShoresVid.FramingController.Calibration;
using ShoresVid.FramingController.Drive;
using ShoresVid.FramingController.Overlay.Picture;

namespace ShoresVid.FramingController.Overlay;

/// <summary>
/// Offline tuning surface for the Follow framing controller. It never touches a camera:
/// a synthetic speaker walks the scripted path, the controller steers a simulated lens,
/// and the trace shows the 10 Hz command it would send over VISCA.
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.Parse("#e8edf6"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#94a1b6"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#4de0d0"));
    private static readonly IBrush PanelBackground = new SolidColorBrush(Color.Parse("#12161f"));
    private static readonly IBrush Separator = new SolidColorBrush(Color.Parse("#232a37"));

    private readonly CameraSetup _setup;
    private readonly SyntheticPictureSource _source;
    private readonly FramingController _controller;
    private readonly ViscaDrive? _drive;
    private readonly string _driveStatus;
    private readonly PreviewSurface _preview = new();
    private readonly TextBlock _traceText = new();
    private readonly TextBlock _statusText = new();
    private readonly TextBlock _shotText = new();
    private readonly TextBlock _phaseText = new();
    private readonly TextBlock _horizonText = new();
    private readonly Button _pauseButton = new() { Content = "Pause" };
    private readonly Queue<string> _trace = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();

    private FramingRule _rule = FramingRule.Default;
    private ControllerOptions _options = new();
    private TimeSpan? _lastStep;
    private TimeSpan _pausedAccumulated;
    private TimeSpan? _pausedAt;
    private bool _paused;

    public MainWindow(string[] args)
    {
        Title = "ShoresVid — Follow framing controller (offline prototype)";
        Width = 1460;
        Height = 940;
        MinWidth = 1080;
        MinHeight = 720;
        Background = new SolidColorBrush(Color.Parse("#090b10"));

        var calibration = LoadCalibration(args);
        var camera = calibration.Cameras.FirstOrDefault(c => !c.Fixed) ?? calibration.Cameras[0];
        _setup = CameraSetup.FromCalibration(camera);
        _controller = new FramingController(_rule, _setup, SyntheticPictureSource.SettledPose(_setup, _rule), _options);
        _source = new SyntheticPictureSource(_setup) { Camera = _controller.Pose };

        var driveRequested = args.Contains("--drive", StringComparer.OrdinalIgnoreCase);

        // The UDP sink is constructed only if every drive check passes; a refused --drive never even
        // opens a socket (the refusal is printed in the header instead).
        var (drive, driveReason) = ViscaDrive.TryCreate(
            calibration,
            camera.Id,
            driveRequested,
            driveRequested ? ip => new UdpViscaSink(ip) : null);
        _drive = drive;
        _driveStatus = driveReason;

        Title = drive is { Sink.IsLive: true }
            ? "ShoresVid — Follow framing controller (DRIVE MODE)"
            : "ShoresVid — Follow framing controller (offline prototype)";

        Content = BuildLayout(calibration, camera);

        _clock.Start();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            _drive?.SendStop();
            (drive?.Sink as IDisposable)?.Dispose();
        };
    }

    private TimeSpan Now => (_pausedAt ?? _clock.Elapsed) - _pausedAccumulated;

    private void Tick()
    {
        var now = Now;

        if (_paused)
        {
            _preview.SetFraming(_rule, _lastCommand, _lastObservation, _controller.PredictionHorizon);
            return;
        }
        _source.Camera = _controller.Pose;
        _source.Advance(now);

        var frame = _source.TryGetLatestFrame();
        if (frame is not null) _preview.SetFrame(frame);

        if (_lastStep is { } lastStep && now - lastStep < TimeSpan.FromMilliseconds(100)) return;

        _lastStep = now;
        var observation = _source.Observe();
        var command = _controller.Step(observation, now);

        _source.Camera = new CameraPose(command.PanDegrees, command.TiltDegrees, command.ZoomPosition);
        _lastCommand = command;
        _lastObservation = observation;

        _drive?.Send(command);

        _preview.SetFraming(_rule, command, observation, _controller.PredictionHorizon);
        Record(command, now);
        UpdateReadouts(command);
    }

    private FramingCommand? _lastCommand;
    private TargetObservation? _lastObservation;

    private void Record(FramingCommand command, TimeSpan now)
    {
        var status = command.Lost ? "LOST hold" : command.InDeadZone ? "dead-zone" : "follow  ";
        var visca = command.Visca.ToHex() + "  zoom-abs " + command.ViscaZoom.ToHex();

        var line = string.Create(CultureInfo.InvariantCulture,
            $"{now.Minutes:00}:{now.Seconds:00}.{now.Milliseconds / 10:00}  " +
            $"pan {command.PanDegrees,7:0.00}° {command.PanRateDegreesPerSecond,6:+0.00;-0.00; 0.00}°/s  " +
            $"tilt {command.TiltDegrees,6:0.00}° {command.TiltRateDegreesPerSecond,5:+0.00;-0.00; 0.00}°/s  " +
            $"zoom {command.ZoomPosition,5:0}  {status}  {visca}");

        _trace.Enqueue(line);
        while (_trace.Count > 30) _trace.Dequeue();
        _traceText.Text = string.Join(Environment.NewLine, _trace.Reverse());
    }

    private void UpdateReadouts(FramingCommand command)
    {
        var atLimit =
            command.PanDegrees <= _setup.PanMinDegrees + 1e-6 ||
            command.PanDegrees >= _setup.PanMaxDegrees - 1e-6;

        _statusText.Text = command.Lost
            ? "LOST — holding still, stop sent"
            : atLimit
                ? "AT TRAVEL LIMIT — holding, stop sent"
                : command.InDeadZone
                    ? "Inside dead zone — no motion, stop sent"
                    : "Following";

        var hfov = _setup.Lens.HfovAt(command.ZoomPosition);
        var personPixels = SpeakerScenario.BodyHeightDegrees / (hfov / 640);
        _shotText.Text = string.Create(CultureInfo.InvariantCulture,
            $"shot {personPixels:0} px of 360  ·  zoom {command.ZoomPosition:0}/{_setup.Lens.MaxPosition:0}  ·  HFOV {hfov:0.0}°  ·  " +
            $"rule {_rule.ShotScale * 100:0}%");

        _phaseText.Text = command.Lost
            ? $"speaker out of frame ({_source.Phase})"
            : $"speaker {_source.Phase} · true azimuth {_source.TrueAzimuthDegrees:+0.0;-0.0;0.0}° · " +
              $"predicted {command.PredictedCentreX:0} px, wanted {command.DesiredCentreX:0} px";

        _horizonText.Text = string.Create(CultureInfo.InvariantCulture,
            $"horizon {_controller.PredictionHorizon.TotalMilliseconds:0} ms — {_controller.PredictionHorizonBasis}");
    }

    private Control BuildLayout(CalibrationSet calibration, CameraCalibration camera)
    {
        var root = new DockPanel();

        var header = BuildHeader(calibration, camera);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var trace = BuildTracePanel();
        DockPanel.SetDock(trace, Dock.Bottom);
        root.Children.Add(trace);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*, 400") };
        body.Children.Add(new Border
        {
            Margin = new Thickness(12),
            Background = new SolidColorBrush(Color.Parse("#0d1017")),
            Child = _preview,
        });

        var controls = new ScrollViewer
        {
            Content = BuildControls(),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Grid.SetColumn(controls, 1);
        body.Children.Add(controls);

        root.Children.Add(body);
        return root;
    }

    private Control BuildHeader(CalibrationSet calibration, CameraCalibration camera)
    {
        var title = new TextBlock
        {
            Text = "Follow framing controller — tuning surface",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = TextBrush,
        };

        var subtitle = new TextBlock
        {
            Text = "Synthetic picture; the lens is simulated from the calibration, not read back. " +
                   _driveStatus,
            FontSize = 12,
            Foreground = Dim,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 760,
        };

        var titleStack = new StackPanel { Spacing = 2 };
        titleStack.Children.Add(title);
        titleStack.Children.Add(subtitle);

        var calibrationText = new TextBlock
        {
            Text = DescribeCalibration(calibration, camera),
            FontSize = 11,
            Foreground = calibration.Source == CalibrationSource.File ? Accent : Dim,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 480,
            TextAlignment = TextAlignment.Right,
        };

        var dock = new DockPanel();
        DockPanel.SetDock(calibrationText, Dock.Right);
        dock.Children.Add(calibrationText);
        dock.Children.Add(titleStack);

        return new Border
        {
            Background = PanelBackground,
            Padding = new Thickness(16, 10),
            BorderBrush = Separator,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = dock,
        };
    }

    private static string DescribeCalibration(CalibrationSet calibration, CameraCalibration camera)
    {
        if (calibration.Source == CalibrationSource.MissingFile)
            return "Calibration: no calibration/cameras.json — PTZOptics reference placeholders " +
                   "(14.4 counts/deg, 58° wide, 20×). These are not measurements.";

        var state = camera.Status ?? "unknown status";
        var fallbacks = camera.UsesReferenceDefaults
            ? " — measured fields are null, so the PTZOptics placeholders are in use; they are not measurements"
            : string.Empty;
        var estimated = camera.UsesEstimatedGeometry
            ? $" — estimated geometry ({string.Join(", ", camera.EstimatedFields.Select(field => $"{field.Field} ({field.Source})"))}); not a measurement"
            : string.Empty;
        return $"Calibration: {Path.GetFileName(calibration.FilePath)} — camera {camera.Id} " +
               $"({camera.Model}), {state}{fallbacks}{estimated}";
    }

    private Control BuildTracePanel()
    {
        _traceText.FontFamily = new FontFamily("Consolas");
        _traceText.FontSize = 12;
        _traceText.Foreground = new SolidColorBrush(Color.Parse("#c8d3e6"));
        _traceText.Text = "waiting for the first 10 Hz tick…";

        var heading = new TextBlock
        {
            Text = "Command trace — the 10 Hz datagrams handed to the drive sink: " +
                   "pan/tilt velocity (81 01 06 01) and absolute zoom (81 01 04 47). " +
                   "Nothing is read back from a camera in this prototype.",
            FontSize = 12,
            Foreground = Dim,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };

        var stack = new StackPanel();
        stack.Children.Add(heading);
        stack.Children.Add(new ScrollViewer { Content = _traceText, Height = 120 });

        return new Border
        {
            Height = 170,
            Background = PanelBackground,
            Padding = new Thickness(16, 10),
            BorderBrush = Separator,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = stack,
        };
    }

    private Control BuildControls()
    {
        var stack = new StackPanel { Margin = new Thickness(16, 12, 16, 16), Spacing = 10 };

        _statusText.FontSize = 13;
        _statusText.FontWeight = FontWeight.SemiBold;
        _statusText.Foreground = Accent;
        _shotText.FontSize = 12;
        _shotText.Foreground = Dim;
        _shotText.TextWrapping = TextWrapping.Wrap;
        _phaseText.FontSize = 12;
        _phaseText.Foreground = Dim;
        _phaseText.TextWrapping = TextWrapping.Wrap;

        stack.Children.Add(SectionHeading("Live"));
        stack.Children.Add(_statusText);
        stack.Children.Add(_shotText);
        stack.Children.Add(_phaseText);
        stack.Children.Add(new Border { Height = 1, Background = Separator, Margin = new Thickness(0, 4) });

        stack.Children.Add(SectionHeading("Framing rule"));

        AddSlider(stack, "Eye line", 0.15, 0.55, _rule.EyeLineFraction,
            v => $"{v * 100:0}% from the top",
            v => _rule = _rule with { EyeLineFraction = v });

        AddSlider(stack, "Shot size", 0.35, 1.0, _rule.ShotScale,
            v => v switch { < 0.55 => $"full ({v * 100:0}%)", < 0.85 => $"waist ({v * 100:0}%)", _ => $"close ({v * 100:0}%)" },
            v => _rule = _rule with { ShotScale = v });

        AddSlider(stack, "Lead room", 0.0, 0.20, _rule.LeadRoomFraction,
            v => $"{v * 100:0}% of frame width",
            v => _rule = _rule with { LeadRoomFraction = v });

        AddSlider(stack, "Dead-zone width", 0.0, 0.50, _rule.DeadZoneWidthFraction,
            v => $"{v * 640:0} px",
            v => _rule = _rule with { DeadZoneWidthFraction = v });

        AddSlider(stack, "Dead-zone height", 0.0, 0.50, _rule.DeadZoneHeightFraction,
            v => $"{v * 360:0} px",
            v => _rule = _rule with { DeadZoneHeightFraction = v });

        AddSlider(stack, "Easing rate", 0.5, 8.0, _rule.EasingRatePerSecond,
            v => $"{v:0.0} /s",
            v => _rule = _rule with { EasingRatePerSecond = v });

        stack.Children.Add(SectionHeading("Controller"));
        _horizonText.FontSize = 11;
        _horizonText.Foreground = Dim;
        _horizonText.TextWrapping = TextWrapping.Wrap;

        AddSlider(stack, "Prediction horizon", 0.0, 300,
            _options.PredictionHorizon?.TotalMilliseconds ?? _controller.PredictionHorizon.TotalMilliseconds,
            v => $"{v:0} ms",
            v => _options = _options with { PredictionHorizon = TimeSpan.FromMilliseconds(v) },
            applyOnChange: false);

        stack.Children.Add(_horizonText);
        stack.Children.Add(new TextBlock
        {
            Text = "100 ms is the NDI preview budget from follow-perception.md — an estimate, not a " +
                   "measurement. The camera's measured command-to-motion is added to it when the " +
                   "calibration file has one; drag the slider to override the whole horizon.",
            FontSize = 11,
            Foreground = Dim,
            TextWrapping = TextWrapping.Wrap,
        });

        stack.Children.Add(SectionHeading("Scenario"));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _pauseButton.Click += (_, _) => TogglePause();
        var reset = new Button { Content = "Reset shot" };
        reset.Click += (_, _) => ResetShot();
        buttons.Children.Add(_pauseButton);
        buttons.Children.Add(reset);
        stack.Children.Add(buttons);

        var visible = new CheckBox { Content = "Speaker visible", IsChecked = true };
        visible.IsCheckedChanged += (_, _) => _source.SpeakerVisible = visible.IsChecked ?? true;
        stack.Children.Add(visible);

        var jitter = new CheckBox { Content = "Pose jitter ±2 px (inside the dead zone)" };
        jitter.IsCheckedChanged += (_, _) => _source.PoseJitterPixels = jitter.IsChecked == true ? 2 : 0;
        stack.Children.Add(jitter);

        stack.Children.Add(new Border { Height = 1, Background = Separator, Margin = new Thickness(0, 6) });

        stack.Children.Add(new TextBlock
        {
            Text = "The dead zone is anchored on the framing point; lead room shifts that point " +
                   "toward travel, so the person sits behind centre with air in front.",
            FontSize = 11,
            Foreground = Dim,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        });

        return stack;
    }

    private void AddSlider(
        StackPanel parent,
        string label,
        double minimum,
        double maximum,
        double value,
        Func<double, string> format,
        Action<double> changed,
        bool applyOnChange = true)
    {
        var valueText = new TextBlock
        {
            Text = format(value),
            FontSize = 12,
            Foreground = Dim,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var header = new DockPanel();
        DockPanel.SetDock(valueText, Dock.Right);
        header.Children.Add(valueText);
        header.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = TextBrush });

        var slider = new Slider
        {
            Minimum = minimum,
            Maximum = maximum,
            Value = value,
            TickFrequency = (maximum - minimum) / 100,
        };

        slider.ValueChanged += (_, _) =>
        {
            valueText.Text = format(slider.Value);
            changed(slider.Value);
            if (applyOnChange) _controller.Retune(_rule);
            else _controller.Retune(_rule, _options);
        };

        var row = new StackPanel { Spacing = 0 };
        row.Children.Add(header);
        row.Children.Add(slider);
        parent.Children.Add(row);
    }

    private static TextBlock SectionHeading(string text) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = FontWeight.SemiBold,
        Foreground = new SolidColorBrush(Color.Parse("#4de0d0")),
        Margin = new Thickness(0, 4, 0, 0),
    };

    private void TogglePause()
    {
        if (_paused)
        {
            if (_pausedAt is { } pausedAt)
                _pausedAccumulated += _clock.Elapsed - pausedAt;
            _pausedAt = null;
            _paused = false;
            _pauseButton.Content = "Pause";
        }
        else
        {
            _pausedAt = _clock.Elapsed;
            _paused = true;
            _pauseButton.Content = "Resume";

            // Pausing abandons the current velocity command: tell the head to stop.
            _drive?.SendStop();
        }
    }

    private void ResetShot()
    {
        // Reset abandons any move in flight before the pose jumps.
        _drive?.SendStop();

        _paused = false;
        _pausedAt = null;
        _pausedAccumulated = TimeSpan.Zero;
        _clock.Restart();

        _controller.ResetPose(SyntheticPictureSource.SettledPose(_setup, _rule));
        _source.Camera = _controller.Pose;

        _lastStep = null;
        _lastCommand = null;
        _lastObservation = null;
        _trace.Clear();
        _traceText.Text = string.Empty;
        _preview.SetFraming(_rule, null, null, _controller.PredictionHorizon);
    }

    private static CalibrationSet LoadCalibration(string[] args)
    {
        var explicitPath = args
            .FirstOrDefault(a => a.StartsWith("--calibration=", StringComparison.OrdinalIgnoreCase))
            ?.Split('=', 2)[1];

        return explicitPath is not null
            ? CalibrationSet.Load(explicitPath)
            : CalibrationSet.Discover(AppContext.BaseDirectory);
    }
}
