using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Follow;

/// <summary>
/// A deterministic constant-velocity Kalman filter over a person box: independent 2-state
/// (position, velocity) filters for centre X, centre Y, width and height. Pure arithmetic, no
/// randomness or wall clock; the tracker passes every delta explicitly.
/// </summary>
internal sealed class ConstantVelocityKalman
{
    private readonly double _processNoise;
    private readonly double _measurementNoise;
    private readonly double _initialVelocityVariance;
    private Axis _x;
    private Axis _y;
    private Axis _width;
    private Axis _height;

    public ConstantVelocityKalman(
        PersonBox box,
        TrackerOptions options)
    {
        _processNoise = Math.Max(0.0, options.KalmanProcessNoise);
        _measurementNoise = Math.Max(1e-6, options.KalmanMeasurementNoise);
        _initialVelocityVariance = Math.Max(0.0, options.KalmanInitialVelocityVariance);
        _x = Axis.Create(box.CentreX, _measurementNoise, _initialVelocityVariance);
        _y = Axis.Create(box.CentreY, _measurementNoise, _initialVelocityVariance);
        _width = Axis.Create(Math.Max(1.0, box.Width), _measurementNoise, _initialVelocityVariance);
        _height = Axis.Create(Math.Max(1.0, box.Height), _measurementNoise, _initialVelocityVariance);
    }

    public PersonBox PredictedBox
    {
        get
        {
            var width = Math.Max(1.0, _width.Position);
            var height = Math.Max(1.0, _height.Position);
            return new PersonBox(
                _x.Position - width / 2.0,
                _y.Position - height / 2.0,
                _x.Position + width / 2.0,
                _y.Position + height / 2.0);
        }
    }

    public void Predict(double dtSeconds)
    {
        var dt = Math.Max(0.0, dtSeconds);
        if (dt == 0)
            return;

        PredictAxis(ref _x, dt, _processNoise);
        PredictAxis(ref _y, dt, _processNoise);
        PredictAxis(ref _width, dt, _processNoise);
        PredictAxis(ref _height, dt, _processNoise);
    }

    public void Update(PersonBox box)
    {
        UpdateAxis(ref _x, box.CentreX, _measurementNoise);
        UpdateAxis(ref _y, box.CentreY, _measurementNoise);
        UpdateAxis(ref _width, Math.Max(1.0, box.Width), _measurementNoise);
        UpdateAxis(ref _height, Math.Max(1.0, box.Height), _measurementNoise);
    }

    public void ForgetVelocity()
    {
        ForgetVelocity(ref _x, _initialVelocityVariance);
        ForgetVelocity(ref _y, _initialVelocityVariance);
        ForgetVelocity(ref _width, _initialVelocityVariance);
        ForgetVelocity(ref _height, _initialVelocityVariance);
    }

    private static void PredictAxis(ref Axis axis, double dt, double q)
    {
        var p00 = axis.P00 + dt * (2.0 * axis.P01 + dt * axis.P11) + q * dt * dt * dt / 3.0;
        var p01 = axis.P01 + dt * axis.P11 + q * dt * dt / 2.0;
        var p11 = axis.P11 + q * dt;
        axis = new Axis(axis.Position + axis.Velocity * dt, axis.Velocity, p00, p01, p11);
    }

    private static void UpdateAxis(ref Axis axis, double measurement, double r)
    {
        var innovation = measurement - axis.Position;
        var s = axis.P00 + r;
        if (s <= 1e-12)
            return;

        var k0 = axis.P00 / s;
        var k1 = axis.P01 / s;
        var p00 = (1.0 - k0) * axis.P00;
        var p01 = (1.0 - k0) * axis.P01;
        var p11 = axis.P11 - k1 * axis.P01;
        axis = new Axis(
            axis.Position + k0 * innovation,
            axis.Velocity + k1 * innovation,
            p00,
            p01,
            p11);
    }

    private static void ForgetVelocity(ref Axis axis, double initialVelocityVariance)
    {
        axis = new Axis(axis.Position, 0.0, axis.P00, 0.0, initialVelocityVariance);
    }

    private readonly record struct Axis(double Position, double Velocity, double P00, double P01, double P11)
    {
        public static Axis Create(double position, double measurementNoise, double initialVelocityVariance) =>
            new(position, 0.0, measurementNoise, 0.0, initialVelocityVariance);
    }
}
