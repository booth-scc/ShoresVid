namespace ShoresVid.Core.Logging;

/// <summary>A console sink, used in Debug builds so a developer sees the same lines as the file.</summary>
public sealed class ConsoleLog : IAppLog
{
    private readonly LogLevel _minimumLevel;
    private readonly TextWriter _writer;
    private readonly TimeProvider _timeProvider;

    public ConsoleLog(LogLevel minimumLevel, TextWriter? writer = null, TimeProvider? timeProvider = null)
    {
        _minimumLevel = minimumLevel;
        _writer = writer ?? Console.Error;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsEnabled(LogLevel level) => level >= _minimumLevel;

    public void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        _writer.WriteLine(LogLineFormatter.Format(_timeProvider.GetUtcNow(), level, eventName, message, fields));
    }
}

/// <summary>Fans one log entry out to several sinks, each applying its own level.</summary>
public sealed class MultiLog(params IAppLog[] logs) : IAppLog
{
    private readonly IAppLog[] _logs = logs ?? throw new ArgumentNullException(nameof(logs));

    public bool IsEnabled(LogLevel level) => _logs.Any(log => log.IsEnabled(level));

    public void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null)
    {
        foreach (var log in _logs)
        {
            if (log.IsEnabled(level))
            {
                log.Write(level, eventName, message, fields);
            }
        }
    }
}
