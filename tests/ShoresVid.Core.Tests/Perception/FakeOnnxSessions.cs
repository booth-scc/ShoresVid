using ShoresVid.Core.Perception;

namespace ShoresVid.Core.Tests.Perception;

internal sealed class FakeSessionFactory : IOnnxSessionFactory
{
    private readonly Func<string, PerceptionExecutionProvider, IOnnxModelSession> _open;

    public FakeSessionFactory(Func<string, PerceptionExecutionProvider, IOnnxModelSession> open) => _open = open;

    public List<PerceptionExecutionProvider> OpenedProviders { get; } = [];

    public IOnnxModelSession Open(string modelPath, PerceptionExecutionProvider provider)
    {
        OpenedProviders.Add(provider);
        return _open(modelPath, provider);
    }
}

internal sealed class FakeOnnxSession : IOnnxModelSession
{
    public FakeOnnxSession(PerceptionExecutionProvider provider) => Provider = provider;

    public PerceptionExecutionProvider Provider { get; }

    public bool Disposed { get; private set; }

    public int Calls { get; private set; }

    public (float[] X, float[] Y) RunPair(
        string inputName,
        float[] input,
        int[] dimensions,
        string outputNameX,
        string outputNameY)
    {
        Calls++;
        throw new NotSupportedException("This fake session only records opens.");
    }

    public float[] RunSingle(
        string inputName,
        float[] input,
        int[] dimensions,
        string outputName)
    {
        Calls++;
        throw new NotSupportedException("This fake session only records opens.");
    }

    public void Dispose() => Disposed = true;
}
