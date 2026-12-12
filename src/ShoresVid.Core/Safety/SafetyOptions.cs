namespace ShoresVid.Core.Safety;

/// <summary>
/// The safety model's two timeouts. Both are constructor-level knobs so tests can drive them with
/// a manual clock instead of sleeping.
/// </summary>
public sealed record SafetyOptions
{
    /// <summary>The caller renews a held move at about 10 Hz; this is how long silence is tolerated.</summary>
    public static readonly TimeSpan DefaultLeaseLifetime = TimeSpan.FromMilliseconds(500);

    /// <summary>The whole of shutdown's best-effort stop pass, not one camera's share.</summary>
    public static readonly TimeSpan DefaultShutdownBudget = TimeSpan.FromSeconds(2);

    public TimeSpan LeaseLifetime { get; init; } = DefaultLeaseLifetime;

    public TimeSpan ShutdownBudget { get; init; } = DefaultShutdownBudget;

    internal void Validate()
    {
        if (LeaseLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LeaseLifetime),
                "A lease must have a positive lifetime.");
        }

        if (ShutdownBudget <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShutdownBudget),
                "Shutdown must have a positive stop budget.");
        }
    }
}
