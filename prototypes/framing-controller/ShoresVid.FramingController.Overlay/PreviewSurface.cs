using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ShoresVid.FramingController.Overlay.Picture;

namespace ShoresVid.FramingController.Overlay;

/// <summary>
/// Draws the latest preview frame and the framing overlay on top: the eye line, the
/// shot-size scale, the dead zone, the detected box, the predicted point and where the
/// controller would put the person.
/// </summary>
public sealed class PreviewSurface : Control
{
    private static readonly IBrush Backdrop = new SolidColorBrush(Color.Parse("#07090d"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#e8edf6"));
    private static readonly IBrush DimLabelBrush = new SolidColorBrush(Color.Parse("#9aa6ba"));
    private static readonly IBrush LeadBrush = new SolidColorBrush(Color.Parse("#3323d6c2"));
    private static readonly IBrush HeadBrush = new SolidColorBrush(Color.Parse("#23d6c2"));

    private static readonly Pen EyeLinePen = new(new SolidColorBrush(Color.Parse("#4de0d0")), 1.2,
        new DashStyle([6, 4], 0));

    private static readonly Pen DeadZonePen = new(new SolidColorBrush(Color.Parse("#f3c14b")), 1.2,
        new DashStyle([5, 4], 0));

    private static readonly Pen ShotScalePen = new(new SolidColorBrush(Color.Parse("#9aa6ba")), 1);
    private static readonly Pen ObservedPen = new(new SolidColorBrush(Color.Parse("#d9e2f0")), 1);
    private static readonly Pen PredictedPen = new(new SolidColorBrush(Color.Parse("#ff8fb1")), 1.2);

    private WriteableBitmap? _bitmap;
    private PreviewFrame? _frame;
    private FramingCommand? _command;
    private TargetObservation? _observation;
    private FramingRule _rule = FramingRule.Default;
    private TimeSpan _predictionHorizon = ControllerOptions.PreviewLatencyBudget;

    public void SetFrame(PreviewFrame frame)
    {
        if (_bitmap is null ||
            _bitmap.PixelSize.Width != frame.Width ||
            _bitmap.PixelSize.Height != frame.Height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize(frame.Width, frame.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
        }

        using (var buffer = _bitmap.Lock())
        {
            if (buffer.RowBytes == frame.Stride)
            {
                Marshal.Copy(frame.Bgra, 0, buffer.Address, frame.Stride * frame.Height);
            }
            else
            {
                var rowBytes = frame.Width * 4;
                for (var y = 0; y < frame.Height; y++)
                    Marshal.Copy(frame.Bgra, y * frame.Stride, buffer.Address + y * buffer.RowBytes, rowBytes);
            }
        }

        _frame = frame;
        InvalidateVisual();
    }

    public void SetFraming(
        FramingRule rule,
        FramingCommand? command,
        TargetObservation? observation,
        TimeSpan predictionHorizon)
    {
        _rule = rule;
        _command = command;
        _observation = observation;
        _predictionHorizon = predictionHorizon;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Backdrop, new Rect(Bounds.Size));

        if (_frame is null || _bitmap is null) return;

        var scale = Math.Min(Bounds.Width / _frame.Width, Bounds.Height / _frame.Height);
        var width = _frame.Width * scale;
        var height = _frame.Height * scale;
        var left = (Bounds.Width - width) / 2;
        var top = (Bounds.Height - height) / 2;
        var destination = new Rect(left, top, width, height);

        context.DrawImage(_bitmap, new Rect(0, 0, _frame.Width, _frame.Height), destination);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#39445a")), 1), destination);

        Point P(double x, double y) => new(left + x * scale, top + y * scale);
        Rect R(double x, double y, double w, double h) => new(left + x * scale, top + y * scale, w * scale, h * scale);

        DrawText(context, new Point(left + 8, top + height - 22), "SYNTHETIC PREVIEW — no camera", DimLabelBrush);

        var geometryWidth = (double)_frame.Width;
        var geometryHeight = (double)_frame.Height;
        var eyeLine = _command?.DesiredEyeLineY ?? _rule.EyeLineFraction * geometryHeight;
        var desiredCentre = _command?.DesiredCentreX ?? geometryWidth / 2;

        // Lead room: shade the space the speaker is walking into.
        if (Math.Abs(desiredCentre - geometryWidth / 2) > 0.5)
        {
            var x0 = Math.Min(desiredCentre, geometryWidth / 2);
            var x1 = Math.Max(desiredCentre, geometryWidth / 2);
            context.FillRectangle(LeadBrush, R(x0, eyeLine - 60, x1 - x0, 120));
        }

        // Eye line.
        context.DrawLine(EyeLinePen, P(0, eyeLine), P(geometryWidth, eyeLine));
        DrawText(context, P(8, eyeLine - 16), $"eye line {_rule.EyeLineFraction:0.00}", EyeLinePen.Brush!);

        // Shot-size scale down the right edge.
        var shotPixels = _rule.ShotScale * geometryHeight;
        var shotTop = eyeLine - 0.10 * shotPixels;
        var shotBottom = shotTop + shotPixels;
        const double bracketX = 620;
        context.DrawLine(ShotScalePen, P(bracketX, shotTop), P(bracketX, shotBottom));
        context.DrawLine(ShotScalePen, P(bracketX - 7, shotTop), P(bracketX + 7, shotTop));
        context.DrawLine(ShotScalePen, P(bracketX - 7, shotBottom), P(bracketX + 7, shotBottom));
        DrawText(context, P(bracketX - 96, (shotTop + shotBottom) / 2 - 7),
            $"shot {_rule.ShotScale * 100:0}%", ShotScalePen.Brush!);

        // Dead zone around the framing point.
        var deadWidth = _rule.DeadZoneWidthFraction * geometryWidth;
        var deadHeight = _rule.DeadZoneHeightFraction * geometryHeight;
        context.DrawRectangle(
            null, DeadZonePen,
            R(desiredCentre - deadWidth / 2, eyeLine - deadHeight / 2, deadWidth, deadHeight));
        DrawText(context, P(desiredCentre - deadWidth / 2, eyeLine - deadHeight / 2 - 16),
            "dead zone", DeadZonePen.Brush!);

        // Where the controller wants the person: the framing point.
        context.DrawEllipse(null, new Pen(HeadBrush, 1.5), P(desiredCentre, eyeLine), 5, 5);
        context.DrawLine(new Pen(HeadBrush, 1), P(desiredCentre - 8, eyeLine), P(desiredCentre + 8, eyeLine));
        context.DrawLine(new Pen(HeadBrush, 1), P(desiredCentre, eyeLine - 8), P(desiredCentre, eyeLine + 8));

        // Detected box, if the picture has a person.
        if (_observation is not null)
        {
            var boxWidth = Math.Max(4, _observation.Height * (SpeakerScenario.BodyWidthDegrees / SpeakerScenario.BodyHeightDegrees));
            context.DrawRectangle(
                null, ObservedPen,
                R(_observation.CentreX - boxWidth / 2, _observation.TopY, boxWidth, _observation.Height));
        }

        // Predicted point: where the latency compensation says the person will be. The label prints
        // the horizon actually in use (preview budget + any measured command-to-motion, or the
        // operator's override) — never a hard-coded number.
        if (_command is not null && !_command.Lost)
        {
            var predicted = P(_command.PredictedCentreX, _command.PredictedEyeLineY);
            context.DrawLine(PredictedPen, predicted + new Vector(-6, -6), predicted + new Vector(6, 6));
            context.DrawLine(PredictedPen, predicted + new Vector(-6, 6), predicted + new Vector(6, -6));
            DrawText(context, predicted + new Vector(9, -14),
                string.Create(CultureInfo.InvariantCulture, $"+{_predictionHorizon.TotalMilliseconds:0} ms"),
                PredictedPen.Brush!);
        }

        if (_command?.Lost == true)
            DrawBanner(context, destination, "LOST — holding the shot; pan/tilt stop sent");
        else if (_command?.InDeadZone == true)
            DrawBanner(context, destination, "inside the dead zone — no motion; pan/tilt stop sent");
    }

    private static void DrawBanner(DrawingContext context, Rect destination, string text)
    {
        var rect = new Rect(destination.X + 12, destination.Y + 12, destination.Width - 24, 28);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#cc111826")), rect);
        DrawText(context, rect.TopLeft + new Vector(10, 5), text, LabelBrush);
    }

    private static void DrawText(DrawingContext context, Point point, string text, IBrush brush)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            12,
            brush);
        context.DrawText(formatted, point);
    }
}
