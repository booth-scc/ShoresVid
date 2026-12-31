namespace ShoresVid.Core.Perception;

/// <summary>Named reasons Follow's perception can be unavailable.</summary>
public enum PerceptionStatus
{
    /// <summary>ONNX sessions are still being prepared off the UI thread.</summary>
    WarmingUp,

    /// <summary>Both ONNX models loaded and sessions are ready.</summary>
    Ready,

    /// <summary>One of the checked-in model files is absent.</summary>
    ModelMissing,

    /// <summary>A model file exists but could not be loaded as an ONNX model.</summary>
    ModelCorrupt,

    /// <summary>The ONNX Runtime native library or execution provider could not be loaded.</summary>
    RuntimeUnavailable,

    /// <summary>An unexpected perception setup failure; the message names it.</summary>
    Faulted,
}

/// <summary>Which ONNX Runtime execution provider is actually running.</summary>
public enum PerceptionExecutionProvider
{
    DirectMl,
    Cpu,
}

/// <summary>
/// Perception's startup state. A non-ready state carries one sentence the screen can show while
/// manual controls, Previews and Shots keep working.
/// </summary>
public sealed record PerceptionAvailability(
    PerceptionStatus Status,
    string Message,
    PerceptionExecutionProvider? Provider = null,
    string? FallbackReason = null)
{
    public const string UnavailablePrefix = "Follow unavailable — ";

    public bool IsReady => Status == PerceptionStatus.Ready;
    public bool IsWarmingUp => Status == PerceptionStatus.WarmingUp;

    public static PerceptionAvailability WarmingUp() => new(
        PerceptionStatus.WarmingUp,
        "perception is warming up off the UI thread");

    public static PerceptionAvailability Ready(
        PerceptionExecutionProvider provider,
        string? fallbackReason = null) => new(
        PerceptionStatus.Ready,
        provider == PerceptionExecutionProvider.Cpu && !string.IsNullOrEmpty(fallbackReason)
            ? $"perception ready on CPU fallback ({fallbackReason})"
            : $"perception ready on {ProviderName(provider)}",
        provider,
        fallbackReason);

    public static PerceptionAvailability ModelMissing(string file, string directory) => new(
        PerceptionStatus.ModelMissing,
        $"{UnavailablePrefix}perception model '{file}' was not found in '{directory}'. " +
        "Reinstall ShoresVid; the models ship inside the app folder and are never downloaded.");

    public static PerceptionAvailability ModelCorrupt(string file, string detail) => new(
        PerceptionStatus.ModelCorrupt,
        $"{UnavailablePrefix}perception model '{file}' could not be loaded: {detail}. " +
        "Reinstall ShoresVid.");

    public static PerceptionAvailability RuntimeUnavailable(string detail) => new(
        PerceptionStatus.RuntimeUnavailable,
        $"{UnavailablePrefix}the ONNX Runtime could not be loaded: {detail}. Reinstall ShoresVid.");

    public static PerceptionAvailability Faulted(string detail) => new(
        PerceptionStatus.Faulted,
        $"{UnavailablePrefix}perception failed to start: {detail}.");

    public static string ProviderName(PerceptionExecutionProvider provider) =>
        provider == PerceptionExecutionProvider.DirectMl ? "DirectML" : "CPU";
}
