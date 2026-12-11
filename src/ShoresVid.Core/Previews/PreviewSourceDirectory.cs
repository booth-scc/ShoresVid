using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Previews;

/// <summary>
/// The discovery seam. The real implementation wraps the NDI finder; tests supply a fake that
/// returns a different list each call, which is how "source disappeared and came back" is exercised
/// without a network.
/// </summary>
public interface INdiSourceFinder : IDisposable
{
    /// <summary>
    /// The source names visible now. Waits up to <paramref name="timeout"/> for discovery to
    /// change, so callers get one explicit timeout per attempt rather than a spin loop.
    /// </summary>
    IReadOnlyList<string> FindSources(TimeSpan timeout);
}

/// <summary>How hard to look before calling a configured name missing.</summary>
public sealed record DiscoveryOptions(TimeSpan Timeout, int Attempts = 2)
{
    public static DiscoveryOptions Default { get; } = new(TimeSpan.FromSeconds(2));
}

/// <summary>
/// Keeps the current binding for every configured Camera. Each <see cref="Refresh"/> asks the
/// finder again; a name that was missing and comes back becomes ready on the next refresh. A retry
/// is another finder wait, not a sleep, and a directory with no missing names is not retried.
/// </summary>
public sealed class PreviewSourceDirectory : IDisposable
{
    private readonly IReadOnlyList<CameraConfig> _cameras;
    private readonly INdiSourceFinder _finder;
    private readonly DiscoveryOptions _options;
    private bool _disposed;

    public PreviewSourceDirectory(
        IReadOnlyList<CameraConfig> cameras,
        INdiSourceFinder finder,
        DiscoveryOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(finder);

        _options = options ?? DiscoveryOptions.Default;
        if (_options.Attempts < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), _options.Attempts, "Discovery must allow at least one attempt.");
        }

        if (_options.Timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), _options.Timeout, "Discovery timeout must be positive.");
        }

        _cameras = cameras;
        _finder = finder;
    }

    /// <summary>The bindings from the most recent refresh; empty before the first one.</summary>
    public IReadOnlyList<PreviewBinding> Current { get; private set; } = [];

    public IReadOnlyList<PreviewBinding> Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        for (var attempt = 1; ; attempt++)
        {
            var bindings = PreviewSourceMapping.Map(_cameras, _finder.FindSources(_options.Timeout));
            Current = bindings;

            var missing = bindings.Any(binding => binding.State == PreviewBindingState.Missing);
            if (!missing || attempt >= _options.Attempts)
            {
                return bindings;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _finder.Dispose();
    }
}
