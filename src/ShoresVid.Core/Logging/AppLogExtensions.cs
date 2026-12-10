namespace ShoresVid.Core.Logging;

public static class AppLogExtensions
{
    public static void Debug(
        this IAppLog log,
        string eventName,
        string message,
        params (string Key, object? Value)[] fields) =>
        log.Write(LogLevel.Debug, eventName, message, ToFields(fields));

    public static void Information(
        this IAppLog log,
        string eventName,
        string message,
        params (string Key, object? Value)[] fields) =>
        log.Write(LogLevel.Information, eventName, message, ToFields(fields));

    public static void Warning(
        this IAppLog log,
        string eventName,
        string message,
        params (string Key, object? Value)[] fields) =>
        log.Write(LogLevel.Warning, eventName, message, ToFields(fields));

    public static void Error(
        this IAppLog log,
        string eventName,
        string message,
        params (string Key, object? Value)[] fields) =>
        log.Write(LogLevel.Error, eventName, message, ToFields(fields));

    private static IReadOnlyDictionary<string, object?>? ToFields((string Key, object? Value)[] fields)
    {
        if (fields.Length == 0)
        {
            return null;
        }

        var dictionary = new Dictionary<string, object?>(fields.Length, StringComparer.Ordinal);
        foreach (var (key, value) in fields)
        {
            dictionary[key] = value;
        }

        return dictionary;
    }
}
