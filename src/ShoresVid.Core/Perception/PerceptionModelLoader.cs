using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Perception;

internal static class PerceptionModelFiles
{
    public const string DirectoryName = "Models";
    public const string DetectorFile = "yolox_nano_person_416.onnx";
    public const string PoseFile = "rtmpose_m_256x192.onnx";
}

internal sealed record PerceptionOptions
{
    public string ModelsDirectory { get; init; } =
        Path.Combine(AppContext.BaseDirectory, PerceptionModelFiles.DirectoryName);

    public TimeSpan FrameStaleAfter { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan ObservationStaleAfter { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan SlowFrameThreshold { get; init; } = TimeSpan.FromMilliseconds(120);

    public float DetectionScoreThreshold { get; init; } = YoloXDecoder.DefaultScoreThreshold;

    public float DetectionIouThreshold { get; init; } = YoloXDecoder.DefaultIouThreshold;

    public int MaxPeople { get; init; } = YoloXDecoder.DefaultMaxDetections;

    public bool TryDirectMl { get; init; } = true;
}

/// <summary>The two ONNX models behind one seam, so a deterministic test can count calls or fault.</summary>
internal interface IPerceptionModelSet : IDisposable
{
    PerceptionExecutionProvider Provider { get; }

    /// <summary>Run YOLOX on a 1x3x416x416 BGR 0-255 tensor; returns the flattened [3549,85] output.</summary>
    float[] Detect(float[] input);

    /// <summary>Run RTMPose on a 1x3x256x192 normalized RGB tensor; returns the two SimCC outputs.</summary>
    (float[] X, float[] Y) EstimatePose(float[] input);
}

internal interface IOnnxModelSession : IDisposable
{
    float[] RunSingle(string inputName, float[] input, int[] dimensions, string outputName);

    (float[] X, float[] Y) RunPair(
        string inputName,
        float[] input,
        int[] dimensions,
        string outputNameX,
        string outputNameY);
}

internal interface IOnnxSessionFactory
{
    IOnnxModelSession Open(string modelPath, PerceptionExecutionProvider provider);
}

internal sealed record PerceptionModelLoadResult(
    IPerceptionModelSet? Models,
    PerceptionAvailability Availability);

/// <summary>
/// Opens both checked-in ONNX models. DirectML is tried first and the session selection falls back
/// to the CPU execution provider through <see cref="IOnnxSessionFactory"/> when DirectML cannot be
/// used. A missing file, corrupt file or unusable runtime becomes a named availability reason; this
/// method never throws for those.
/// </summary>
internal static class PerceptionModelLoader
{
    public static PerceptionModelLoadResult Load(
        string modelsDirectory,
        IAppLog log,
        PerceptionOptions? options = null,
        IOnnxSessionFactory? sessionFactory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsDirectory);
        ArgumentNullException.ThrowIfNull(log);

        options ??= new PerceptionOptions();
        sessionFactory ??= OnnxSessionFactory.Instance;

        var detectorPath = Path.Combine(modelsDirectory, PerceptionModelFiles.DetectorFile);
        var posePath = Path.Combine(modelsDirectory, PerceptionModelFiles.PoseFile);

        foreach (var (file, path) in new[]
                 {
                     (PerceptionModelFiles.DetectorFile, detectorPath),
                     (PerceptionModelFiles.PoseFile, posePath),
                 })
        {
            if (!File.Exists(path))
            {
                var missing = PerceptionAvailability.ModelMissing(file, modelsDirectory);
                LogUnavailable(log, missing, path);
                return new PerceptionModelLoadResult(null, missing);
            }

            try
            {
                if (new FileInfo(path).Length == 0)
                {
                    var corrupt = PerceptionAvailability.ModelCorrupt(file, "the file is empty");
                    LogUnavailable(log, corrupt, path);
                    return new PerceptionModelLoadResult(null, corrupt);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                var corrupt = PerceptionAvailability.ModelCorrupt(file, exception.Message);
                LogUnavailable(log, corrupt, path);
                return new PerceptionModelLoadResult(null, corrupt);
            }
        }

        var providers = options.TryDirectMl
            ? new[] { PerceptionExecutionProvider.DirectMl, PerceptionExecutionProvider.Cpu }
            : new[] { PerceptionExecutionProvider.Cpu };

        string? fallbackReason = null;
        Exception? lastFailure = null;
        string lastFile = PerceptionModelFiles.DetectorFile;
        string lastPath = detectorPath;

        foreach (var provider in providers)
        {
            IOnnxModelSession? detector = null;
            IOnnxModelSession? pose = null;
            try
            {
                lastFile = PerceptionModelFiles.DetectorFile;
                lastPath = detectorPath;
                detector = sessionFactory.Open(detectorPath, provider);

                lastFile = PerceptionModelFiles.PoseFile;
                lastPath = posePath;
                pose = sessionFactory.Open(posePath, provider);

                var models = new OnnxPerceptionModelSet(detector, pose, provider);
                detector = null;
                pose = null;
                var availability = PerceptionAvailability.Ready(provider, fallbackReason);
                log.Information(
                    "perception.ready",
                    availability.Message,
                    ("provider", PerceptionAvailability.ProviderName(provider)),
                    ("fallback-reason", fallbackReason),
                    ("detector", detectorPath),
                    ("pose", posePath));
                return new PerceptionModelLoadResult(models, availability);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                detector?.Dispose();
                pose?.Dispose();
                lastFailure = exception;

                if (provider == PerceptionExecutionProvider.DirectMl)
                {
                    fallbackReason = $"{exception.GetType().Name}: {exception.Message}";
                    log.Warning(
                        "perception.provider.fallback",
                        "DirectML execution provider is unavailable; falling back to the CPU provider",
                        ("provider", "DirectML"),
                        ("fallback", "CPU"),
                        ("reason", fallbackReason));
                    continue;
                }
            }
        }

        var failure = lastFailure ?? new InvalidOperationException("no execution provider was available");
        PerceptionAvailability unavailableReason;
        if (IsRuntimeFailure(failure))
        {
            unavailableReason = PerceptionAvailability.RuntimeUnavailable(failure.Message);
        }
        else
        {
            unavailableReason = PerceptionAvailability.ModelCorrupt(lastFile, failure.Message);
        }

        LogUnavailable(log, unavailableReason, lastPath);
        return new PerceptionModelLoadResult(null, unavailableReason);
    }

    private static void LogUnavailable(IAppLog log, PerceptionAvailability availability, string path) =>
        log.Error(
            "perception.unavailable",
            availability.Message,
            ("status", availability.Status.ToString()),
            ("path", path));

    private static bool IsRuntimeFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException)
            {
                return true;
            }

            if (current is FileNotFoundException fileNotFound &&
                fileNotFound.FileName?.Contains("onnxruntime", StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class OnnxSessionFactory : IOnnxSessionFactory
{
    public static OnnxSessionFactory Instance { get; } = new();

    public IOnnxModelSession Open(string modelPath, PerceptionExecutionProvider provider) =>
        new OnnxModelSession(modelPath, provider);
}

internal sealed class OnnxModelSession : IOnnxModelSession
{
    private readonly InferenceSession _session;

    public OnnxModelSession(string modelPath, PerceptionExecutionProvider provider)
    {
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };

        if (provider == PerceptionExecutionProvider.DirectMl)
        {
            options.AppendExecutionProvider_DML(0);
        }
        else
        {
            options.AppendExecutionProvider_CPU(0);
        }

        _session = new InferenceSession(modelPath, options);
    }

    public float[] RunSingle(string inputName, float[] input, int[] dimensions, string outputName)
    {
        var tensor = new DenseTensor<float>(input, dimensions);
        using var result = _session.Run([NamedOnnxValue.CreateFromTensor(inputName, tensor)]);
        var output = result.First(value => value.Name == outputName).AsTensor<float>();
        return output.ToArray();
    }

    public (float[] X, float[] Y) RunPair(
        string inputName,
        float[] input,
        int[] dimensions,
        string outputNameX,
        string outputNameY)
    {
        var tensor = new DenseTensor<float>(input, dimensions);
        using var result = _session.Run([NamedOnnxValue.CreateFromTensor(inputName, tensor)]);
        var x = result.First(value => value.Name == outputNameX).AsTensor<float>().ToArray();
        var y = result.First(value => value.Name == outputNameY).AsTensor<float>().ToArray();
        return (x, y);
    }

    public void Dispose() => _session.Dispose();
}

internal sealed class OnnxPerceptionModelSet : IPerceptionModelSet
{
    private const string DetectorInput = "images";
    private const string DetectorOutput = "output";
    private const string PoseInput = "input";
    private const string PoseOutputX = "simcc_x";
    private const string PoseOutputY = "simcc_y";

    private static readonly int[] DetectorDimensions = [1, 3, 416, 416];
    private static readonly int[] PoseDimensions = [1, 3, 256, 192];

    private readonly IOnnxModelSession _detector;
    private readonly IOnnxModelSession _pose;

    public OnnxPerceptionModelSet(
        IOnnxModelSession detector,
        IOnnxModelSession pose,
        PerceptionExecutionProvider provider)
    {
        _detector = detector;
        _pose = pose;
        Provider = provider;
    }

    public PerceptionExecutionProvider Provider { get; }

    public float[] Detect(float[] input) =>
        _detector.RunSingle(DetectorInput, input, DetectorDimensions, DetectorOutput);

    public (float[] X, float[] Y) EstimatePose(float[] input) =>
        _pose.RunPair(PoseInput, input, PoseDimensions, PoseOutputX, PoseOutputY);

    public void Dispose()
    {
        _detector.Dispose();
        _pose.Dispose();
    }
}
