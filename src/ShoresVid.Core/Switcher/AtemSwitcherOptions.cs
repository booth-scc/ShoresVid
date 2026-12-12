using ShoresVid.Core.Configuration;

namespace ShoresVid.Core.Switcher;

/// <summary>
/// Connection and timing settings for the ATEM reader. The config supplies only the host and
/// port; everything else has a safe default and is usually overridden by tests or a future
/// diagnostic screen.
/// </summary>
public sealed record AtemSwitcherOptions
{
    public required string Host { get; init; }

    public int Port { get; init; } = 9910;

    /// <summary>How long to wait for the switcher's handshake reply.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>No valid packet for this long means the switcher state is unknown.</summary>
    public TimeSpan SilenceTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often to send an empty reliable packet so the session stays alive.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan InitialReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxReconnectDelay { get; init; } = TimeSpan.FromSeconds(30);

    public static AtemSwitcherOptions FromConfig(SwitcherConfig switcher)
    {
        ArgumentNullException.ThrowIfNull(switcher);
        return new AtemSwitcherOptions { Host = switcher.Host, Port = switcher.Port };
    }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host))
        {
            throw new ArgumentException("The ATEM host is required.", nameof(Host));
        }

        if (Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(Port), Port, "The ATEM port is 1-65535.");
        }

        if (ConnectTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ConnectTimeout));
        }

        if (SilenceTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(SilenceTimeout));
        }

        if (KeepAliveInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(KeepAliveInterval));
        }

        if (InitialReconnectDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(InitialReconnectDelay));
        }

        if (MaxReconnectDelay < InitialReconnectDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxReconnectDelay),
                "The maximum reconnect delay cannot be shorter than the initial delay.");
        }
    }
}
