using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Perception;

internal sealed class FakePerceptionModelSet : IPerceptionModelSet
{
    private int _detectCalls;
    private int _poseCalls;

    public PerceptionExecutionProvider Provider { get; set; } = PerceptionExecutionProvider.Cpu;

    public Func<float[], float[]> DetectHandler { get; set; } =
        _ => throw new InvalidOperationException("No detector handler was configured.");

    public Func<float[], (float[] X, float[] Y)> PoseHandler { get; set; } =
        _ => throw new InvalidOperationException("No pose handler was configured.");

    public int DetectCalls => Volatile.Read(ref _detectCalls);

    public int PoseCalls => Volatile.Read(ref _poseCalls);

    public bool Disposed { get; private set; }

    public float[] Detect(float[] input)
    {
        Interlocked.Increment(ref _detectCalls);
        return DetectHandler(input);
    }

    public (float[] X, float[] Y) EstimatePose(float[] input)
    {
        Interlocked.Increment(ref _poseCalls);
        return PoseHandler(input);
    }

    public void Dispose() => Disposed = true;
}
