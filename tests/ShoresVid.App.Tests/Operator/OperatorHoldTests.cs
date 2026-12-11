using ShoresVid.App.Operator;
using ShoresVid.Core.Actuation;
using ShoresVid.Core.Cameras;
using ShoresVid.Core.Safety;

namespace ShoresVid.App.Tests.Operator;

/// <summary>
/// A press is a hold, not a single click. The screen repeats an absolute nudge while the pointer is
/// down, renews the safety lease at ~10 Hz, and stops on pointer-up or on any safety stop. A Live
/// press raises one confirmation, not one per repeat.
/// </summary>
public class OperatorHoldTests
{
    [Fact]
    public async Task A_held_move_sends_an_absolute_nudge_and_repeats_on_the_hold_interval()
    {
        var clock = new FakeClock();
        var safety = new FakeSafetyStops();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();

        Assert.Equal(["nudge cam-3 120 0"], commands.Calls);
        Assert.Equal([TestConfig.Cam3], safety.Begins);

        clock.Advance(OperatorScreenViewModel.HoldRepeatInterval);
        await screen.PumpHoldAsync();

        Assert.Equal(["nudge cam-3 120 0", "nudge cam-3 120 0"], commands.Calls);
        Assert.NotEmpty(safety.Renews);
    }

    [Fact]
    public async Task A_held_move_releases_on_pointer_up_and_never_repeats_again()
    {
        var clock = new FakeClock();
        var safety = new FakeSafetyStops();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();
        await screen.EndHoldAsync();

        Assert.Equal([TestConfig.Cam3], safety.Releases);
        Assert.Single(commands.Calls);

        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();

        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task A_held_move_renews_the_lease_at_ten_hertz_but_only_nudges_every_200_ms()
    {
        var clock = new FakeClock();
        var safety = new FakeSafetyStops();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();

        clock.Advance(OperatorScreenViewModel.HoldRenewInterval);
        await screen.PumpHoldAsync();

        Assert.Single(safety.Renews);
        Assert.Single(commands.Calls);

        clock.Advance(OperatorScreenViewModel.HoldRenewInterval);
        await screen.PumpHoldAsync();

        Assert.Equal(2, safety.Renews.Count);
        Assert.Equal(2, commands.Calls.Count);
    }

    [Fact]
    public async Task A_held_move_stops_when_its_lease_lapses()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();
        safety.Raise(SafetyStopCause.LeaseLost, SafetyStopDelivery.Delivered);

        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();

        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task A_held_move_stops_when_Next_changes()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();
        safety.Raise(SafetyStopCause.NextChanged, SafetyStopDelivery.Delivered);

        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();

        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task A_held_move_stops_when_its_camera_goes_Live()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();
        safety.Raise(SafetyStopCause.WentLive, SafetyStopDelivery.Delivered);

        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();

        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task When_the_supervisor_will_not_renew_the_screen_stops_nudging()
    {
        var safety = new FakeSafetyStops { RenewResult = false };
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();

        clock.Advance(TimeSpan.FromSeconds(1));
        await screen.PumpHoldAsync();

        Assert.Single(commands.Calls);
        Assert.Empty(safety.Releases);
    }

    [Fact]
    public async Task A_control_that_becomes_disabled_releases_the_held_move()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();

        commands.Statuses[TestConfig.Cam3] = new CameraStatus(
            TestConfig.Cam3,
            CameraConnectionState.Offline,
            new CameraPosition(400, 500, 600));
        screen.Refresh();
        await screen.PumpHoldAsync();

        Assert.Equal([TestConfig.Cam3], safety.Releases);
        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task A_safety_stop_that_arrives_mid_nudge_wins_over_release_and_sends_no_more()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        var log = new RecordingLog();
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety,
            log: log);

        // The supervisor decides NextChanged while the repeat nudge is in flight. The old code
        // cleared _hold from the event thread but a concurrent pump could still nudge, and a
        // pointer-up/disabled panel could then send ReleaseAsync over the supervisor's stop.
        commands.DuringNudge = () =>
            safety.Raise(SafetyStopCause.NextChanged, SafetyStopDelivery.Delivered);

        await screen.BeginPanPositiveHoldAsync();
        Assert.Single(commands.Calls);

        commands.DuringNudge = null;
        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();
        await screen.EndHoldAsync();

        Assert.Single(commands.Calls);
        Assert.Empty(safety.Releases);
        Assert.Contains(
            log.Events,
            entry => entry.EventName == "actuation.hold.stopped" &&
                     entry.Message.Contains("NextChanged", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_Live_press_raises_one_confirmation_and_does_not_repeat()
    {
        var safety = new FakeSafetyStops();
        var clock = new FakeClock();
        var commands = TestConfig.OnlineCommands();
        commands.LiveCameras.Add(TestConfig.Cam3);
        var screen = ScreenFactory.Create(
            Stable(1, 3),
            commands,
            ScreenFactory.HealthyPreviews(),
            clock: clock,
            safetyStops: safety);

        await screen.BeginPanPositiveHoldAsync();

        Assert.True(screen.HasPendingConfirmation);
        Assert.Single(commands.Calls);
        Assert.Equal([TestConfig.Cam3], safety.Abandons);
        Assert.Empty(safety.Releases);

        clock.Advance(TimeSpan.FromSeconds(2));
        await screen.PumpHoldAsync();

        Assert.True(screen.HasPendingConfirmation);
        Assert.Single(commands.Calls);
    }

    private static FakeSwitcher Stable(int live, int next)
    {
        var switcher = new FakeSwitcher();
        switcher.Stable(live, next);
        return switcher;
    }
}
