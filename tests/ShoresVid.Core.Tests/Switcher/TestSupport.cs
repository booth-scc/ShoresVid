using System.Diagnostics;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

internal sealed record LogEntry(
    LogLevel Level,
    string EventName,
    string Message,
    IReadOnlyDictionary<string, object?>? Fields);

internal sealed class RecordingLog : IAppLog
{
    private readonly Lock _gate = new();
    private readonly List<LogEntry> _entries = [];

    public bool IsEnabled(LogLevel level) => true;

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        lock (_gate)
        {
            _entries.Add(new LogEntry(level, eventName, message, fields));
        }
    }

    public bool Contains(string eventName, LogLevel level) =>
        Entries.Any(entry => entry.EventName == eventName && entry.Level == level);

    public bool ContainsField(string eventName, string key, object? value) =>
        Entries.Any(entry =>
            entry.EventName == eventName &&
            entry.Fields is not null &&
            entry.Fields.TryGetValue(key, out var actual) &&
            Equals(actual, value));
}

internal static class Eventually
{
    public static async Task<T> Until<T>(
        Func<T?> probe,
        string description,
        TimeSpan? timeout = null)
        where T : class
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? TimeSpan.FromSeconds(5);

        while (deadline.Elapsed < limit)
        {
            if (probe() is { } value)
            {
                return value;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"Timed out waiting for {description} after {limit}.");
    }

    public static Task Until(Func<bool> probe, string description, TimeSpan? timeout = null) =>
        Until(() => probe() ? new object() : null, description, timeout);
}
