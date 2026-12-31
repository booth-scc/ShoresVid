using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests.Perception;

internal sealed record PerceptionLogEntry(
    LogLevel Level,
    string EventName,
    string Message,
    IReadOnlyDictionary<string, object?>? Fields);

internal sealed class PerceptionRecordingLog : IAppLog
{
    private readonly Lock _gate = new();
    private readonly List<PerceptionLogEntry> _entries = [];

    public IReadOnlyList<PerceptionLogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public bool IsEnabled(LogLevel level) => true;

    public void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        lock (_gate)
        {
            _entries.Add(new PerceptionLogEntry(level, eventName, message, fields));
        }
    }
}

/// <summary>A manual Stopwatch-tick clock for deterministic slow-frame and staleness tests.</summary>
internal sealed class ManualTickClock
{
    public long Now { get; set; } = 1_000_000;

    public long GetTicks() => Now;

    public void Advance(TimeSpan by) =>
        Now += (long)(by.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
}
