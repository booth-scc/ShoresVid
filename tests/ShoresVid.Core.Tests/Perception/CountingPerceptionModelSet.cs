using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Perception;

internal sealed class CountingPerceptionModelSet : IPerceptionModelSet
{
    private readonly IPerceptionModelSet _inner;
    private int _detectCalls;
    private int _poseCalls;

    public CountingPerceptionModelSet(IPerceptionModelSet inner) => _inner = inner;

    public PerceptionExecutionProvider Provider => _inner.Provider;

    public int DetectCalls => Volatile.Read(ref _detectCalls);

    public int PoseCalls => Volatile.Read(ref _poseCalls);

    public float[] Detect(float[] input)
    {
        Interlocked.Increment(ref _detectCalls);
        return _inner.Detect(input);
    }

    public (float[] X, float[] Y) EstimatePose(float[] input)
    {
        Interlocked.Increment(ref _poseCalls);
        return _inner.EstimatePose(input);
    }

    public void Dispose() => _inner.Dispose();
}
