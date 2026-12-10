using ShoresVid.Core.Safety;
using ShoresVid.Core.Tests.Actuation;

namespace ShoresVid.Core.Tests.Safety;

/// <summary>
/// The Guard fixture plus a supervisor over it. Every test drives the manual clock and the fake
/// transports, so no assertion depends on the wall clock.
/// </summary>
internal sealed class SafetyFixture : IAsyncDisposable
{
    public const string Cam1 = GuardFixture.Cam1;

    public const string Cam3 = GuardFixture.Cam3;

    public SafetyFixture(int live = 1, int next = 3)
    {
        Guard = new GuardFixture(live: live, next: next);
        Supervisor = new CameraSafetySupervisor(
            Guard.Service,
            Guard.Switcher,
            Guard.Log,
            Guard.Clock,
            new SafetyOptions
            {
                LeaseLifetime = TimeSpan.FromMilliseconds(500),
                ShutdownBudget = TimeSpan.FromSeconds(2),
            });
    }

    public GuardFixture Guard { get; }

    public CameraSafetySupervisor Supervisor { get; }

    public ValueTask DisposeAsync() => Supervisor.DisposeAsync();
}
