namespace ShoresVid.Core.Follow;

/// <summary>
/// Constant-velocity estimate from recent observations, computed as a least-squares slope over a
/// short window. The window is the smoothing: a single noisy keypoint cannot move the prediction
/// far, and a steady walk is estimated without lag.
/// </summary>
public sealed class TargetMotion
{
    private readonly List<(double Seconds, double X, double Y)> _samples = [];

    public double VelocityXPixelsPerSecond { get; private set; }
    public double VelocityYPixelsPerSecond { get; private set; }

    public void Observe(double x, double y, TimeSpan timestamp, TimeSpan window)
    {
        var seconds = timestamp.TotalSeconds;
        _samples.Add((seconds, x, y));

        var cutoff = seconds - window.TotalSeconds;
        while (_samples.Count > 2 && _samples[0].Seconds < cutoff)
            _samples.RemoveAt(0);
        if (_samples.Count > 64) _samples.RemoveRange(0, _samples.Count - 64);

        Estimate();
    }

    /// <summary>The person is Lost: forget the velocity so reacquisition cannot cause a jump.</summary>
    public void Reset()
    {
        _samples.Clear();
        VelocityXPixelsPerSecond = 0;
        VelocityYPixelsPerSecond = 0;
    }

    private void Estimate()
    {
        if (_samples.Count < 2)
        {
            VelocityXPixelsPerSecond = 0;
            VelocityYPixelsPerSecond = 0;
            return;
        }

        var meanT = _samples.Average(sample => sample.Seconds);
        var meanX = _samples.Average(sample => sample.X);
        var meanY = _samples.Average(sample => sample.Y);

        double numeratorX = 0, numeratorY = 0, denominator = 0;
        foreach (var (seconds, x, y) in _samples)
        {
            var dt = seconds - meanT;
            numeratorX += dt * (x - meanX);
            numeratorY += dt * (y - meanY);
            denominator += dt * dt;
        }

        if (denominator <= 1e-9)
        {
            VelocityXPixelsPerSecond = 0;
            VelocityYPixelsPerSecond = 0;
            return;
        }

        VelocityXPixelsPerSecond = numeratorX / denominator;
        VelocityYPixelsPerSecond = numeratorY / denominator;
    }
}
