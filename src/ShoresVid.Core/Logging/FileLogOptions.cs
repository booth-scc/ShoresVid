namespace ShoresVid.Core.Logging;

/// <summary>Tuning for the rolling file log. Defaults are the ticket's 7-day or 50 MB cap.</summary>
public sealed record FileLogOptions
{
    public long MaxFileBytes { get; init; } = 50L * 1024 * 1024;

    public long MaxTotalBytes { get; init; } = 50L * 1024 * 1024;

    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(7);
}
