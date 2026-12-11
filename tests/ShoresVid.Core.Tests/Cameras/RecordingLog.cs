using ShoresVid.Core.Logging;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>Captures structured log entries so a test can assert a failure was said out loud.</summary>
internal sealed class RecordingLog : IAppLog
{
    private readonly Lock _gate = new();
    private readonly List<Entry> _entries = [];

    public bool IsEnabled(LogLevel level) => true;

    public void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        lock (_gate)
        {
            _entries.Add(new Entry(level, eventName, message, fields));
        }
    }

    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public bool Contains(string eventName, LogLevel? level = null) =>
        Entries.Any(entry =>
            entry.EventName == eventName && (level is null || entry.Level == level));

    public Entry? Last(string eventName) =>
        Entries.LastOrDefault(entry => entry.EventName == eventName);

    internal sealed record Entry(
        LogLevel Level,
        string EventName,
        string Message,
        IReadOnlyDictionary<string, object?>? Fields);
}
