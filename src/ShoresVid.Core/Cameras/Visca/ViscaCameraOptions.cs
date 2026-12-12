namespace ShoresVid.Core.Cameras.Visca;

/// <summary>
/// The timing and queue policy of one transport. The defaults are starting points from
/// docs/research/birddog-x4-visca.md — not measured camera behaviour — and every one is a
/// constructor-level knob because the safe rates are OUTSTANDING (research §5.2, §10 step 8).
/// </summary>
public sealed record ViscaCameraOptions
{
    /// <summary>How long a command waits for its first reply (ACK/error) before timing out.</summary>
    public TimeSpan AckTimeout { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How long a command that was ACKed waits for completion. This is separate from
    /// <see cref="AckTimeout"/> because a full-travel absolute move takes seconds, not 100 ms, and
    /// timing it out would misreport a working camera.
    /// </summary>
    public TimeSpan CompletionTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Minimum gap between absolute move starts. 200 ms is the research note's 5 Hz start.</summary>
    public TimeSpan CommandPacing { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Minimum gap between position polls: 100 ms is the 10 Hz ceiling.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>First probe interval while Offline; doubles up to <see cref="ReconnectBackoffMax"/>.</summary>
    public TimeSpan ReconnectBackoffInitial { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan ReconnectBackoffMax { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Consecutive unanswered conversations before the camera is declared Offline.</summary>
    public int OfflineAfterConsecutiveFailures { get; init; } = 3;

    /// <summary>Queued plus in-flight moves. Two matches the camera's two command sockets.</summary>
    public int MaxOutstandingMoves { get; init; } = 2;

    /// <summary>One send plus one idempotent retry; absolute moves are the only retried commands.</summary>
    public int MaxAttemptsPerMove { get; init; } = 2;

    /// <summary>How long dispose waits for the final stop to be acknowledged before closing.</summary>
    public TimeSpan ShutdownStopBudget { get; init; } = TimeSpan.FromMilliseconds(500);

    internal void Validate()
    {
        if (AckTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(AckTimeout), "The ACK timeout must be positive.");
        }

        if (CompletionTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CompletionTimeout), "The completion timeout must be positive.");
        }

        if (CommandPacing < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CommandPacing), "Pacing cannot be negative.");
        }

        if (PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PollInterval), "The poll interval must be positive.");
        }

        if (ReconnectBackoffInitial <= TimeSpan.Zero || ReconnectBackoffMax < ReconnectBackoffInitial)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReconnectBackoffInitial),
                "Reconnect backoff must start positive and end at or above its first interval.");
        }

        if (OfflineAfterConsecutiveFailures < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(OfflineAfterConsecutiveFailures),
                "Offline is decided after at least one unanswered conversation.");
        }

        if (MaxOutstandingMoves < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxOutstandingMoves), "At least one move must fit.");
        }

        if (MaxAttemptsPerMove < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxAttemptsPerMove), "A move needs at least one attempt.");
        }

        if (ShutdownStopBudget <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ShutdownStopBudget), "Dispose needs a positive stop budget.");
        }
    }
}
