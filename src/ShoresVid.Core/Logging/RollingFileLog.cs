using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShoresVid.Core.Logging;

/// <summary>
/// A daily rolling, size-capped UTF-8 file log. Files are named
/// <c>shoresvid-yyyy-MM-dd.log</c>, then <c>shoresvid-yyyy-MM-dd.1.log</c> when one day fills up.
/// Entries older than the retention window and the oldest entries above the folder cap are deleted.
/// </summary>
public sealed partial class RollingFileLog : IAppLog, IDisposable
{
    private readonly string _directory;
    private readonly LogLevel _minimumLevel;
    private readonly FileLogOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();

    private StreamWriter? _writer;
    private DateTime _activeDate;
    private int _activeSequence;

    public RollingFileLog(
        string directory,
        LogLevel minimumLevel,
        FileLogOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        _directory = Path.GetFullPath(directory);
        _minimumLevel = minimumLevel;
        _options = options ?? new FileLogOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (_options.MaxFileBytes <= 0 || _options.MaxTotalBytes <= 0 || _options.Retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "FileLogOptions needs positive size and retention limits.");
        }

        Directory.CreateDirectory(_directory);
        Prune(_timeProvider.GetUtcNow().UtcDateTime.Date);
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

        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        ArgumentNullException.ThrowIfNull(message);

        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            EnsureWriter(now.UtcDateTime.Date);
            var line = LogLineFormatter.Format(now, level, eventName, message, fields);
            _writer!.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            CloseWriter();
        }
    }

    private void EnsureWriter(DateTime today)
    {
        if (_writer is not null && today == _activeDate && _writer.BaseStream.Length < _options.MaxFileBytes)
        {
            return;
        }

        CloseWriter();

        if (today != _activeDate)
        {
            _activeDate = today;
            _activeSequence = 0;
            Prune(today);
        }
        else
        {
            _activeSequence++;
        }

        string path;
        do
        {
            path = PathFor(_activeDate, _activeSequence);
            if (!File.Exists(path) || new FileInfo(path).Length < _options.MaxFileBytes)
            {
                break;
            }

            _activeSequence++;
        }
        while (true);

        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true,
        };
    }

    private void CloseWriter()
    {
        _writer?.Dispose();
        _writer = null;
    }

    private string PathFor(DateTime date, int sequence) =>
        sequence == 0
            ? Path.Combine(_directory, $"shoresvid-{date:yyyy-MM-dd}.log")
            : Path.Combine(_directory, $"shoresvid-{date:yyyy-MM-dd}.{sequence.ToString(CultureInfo.InvariantCulture)}.log");

    private void Prune(DateTime today)
    {
        var files = new List<LogFileEntry>();
        foreach (var path in Directory.EnumerateFiles(_directory, "shoresvid-*.log"))
        {
            var match = LogFilePattern().Match(Path.GetFileName(path));
            if (!match.Success)
            {
                continue;
            }

            var date = DateTime.ParseExact(
                match.Groups[1].Value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal).Date;
            var sequence = match.Groups[2].Success
                ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)
                : 0;

            if (today - date >= _options.Retention)
            {
                TryDelete(path);
                continue;
            }

            files.Add(new LogFileEntry(path, date, sequence, new FileInfo(path).Length));
        }

        var totalBytes = files.Sum(file => file.Length);
        foreach (var file in files.OrderBy(file => file.Date).ThenBy(file => file.Sequence))
        {
            if (totalBytes <= _options.MaxTotalBytes)
            {
                break;
            }

            if (TryDelete(file.Path))
            {
                totalBytes -= file.Length;
            }
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^shoresvid-(\d{4}-\d{2}-\d{2})(?:\.(\d+))?\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex LogFilePattern();

    private sealed record LogFileEntry(string Path, DateTime Date, int Sequence, long Length);
}

internal static class LogLineFormatter
{
    public static string Format(
        DateTimeOffset timestamp,
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields)
    {
        var builder = new StringBuilder(160);
        builder.Append(timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        builder.Append(" [").Append(level).Append("] ");
        builder.Append(eventName).Append(": ").Append(message.ReplaceLineEndings(" "));

        if (fields is not null)
        {
            foreach (var (key, value) in fields)
            {
                builder.Append(' ').Append(key).Append('=').Append(FormatValue(value));
            }
        }

        return builder.ToString();
    }

    private static string FormatValue(object? value) => value switch
    {
        null => "null",
        string text => JsonSerializer.Serialize(text),
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value, value.GetType()),
    };
}
