namespace ShoresVid.Core.Logging;

/// <summary>
/// The app's logging seam. Event names and fields are structured so later tickets can record
/// actuation decisions (the guard) without parsing prose.
/// </summary>
public interface IAppLog
{
    bool IsEnabled(LogLevel level);

    void Write(
        LogLevel level,
        string eventName,
        string message,
        IReadOnlyDictionary<string, object?>? fields = null);
}
