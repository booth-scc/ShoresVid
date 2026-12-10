using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

public class SwitcherStateMachineTests
{
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    [Fact]
    public void A_new_state_machine_reports_unknown_and_disconnected()
    {
        var clock = new ManualTime();
        var machine = new SwitcherStateMachine(Silence, clock);

        var snapshot = machine.Snapshot();

        Assert.Equal(SwitcherConnection.Disconnected, snapshot.Connection);
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
        Assert.Empty(snapshot.OnAirInputs);
        Assert.Null(snapshot.LastKnown);
        Assert.Null(snapshot.UpdatedAt);
        Assert.Null(snapshot.Age);
        Assert.False(snapshot.IsUsable);
    }

    [Fact]
    public void Connecting_is_reported_but_live_and_next_stay_unknown()
    {
        var clock = new ManualTime();
        var machine = new SwitcherStateMachine(Silence, clock);

        machine.BeginConnection();

        var snapshot = machine.Snapshot();
        Assert.Equal(SwitcherConnection.Connecting, snapshot.Connection);
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
    }

    [Fact]
    public void A_handshake_alone_does_not_make_live_known()
    {
        var clock = new ManualTime();
        var machine = new SwitcherStateMachine(Silence, clock);
        machine.BeginConnection();

        machine.HandshakeAccepted();

        var snapshot = machine.Snapshot();
        Assert.Equal(SwitcherConnection.Connected, snapshot.Connection);
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
    }

    [Fact]
    public void One_input_after_the_handshake_is_not_enough_to_report_a_stable_state()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);

        machine.ProgramInput(3);

        var snapshot = machine.Snapshot();
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
    }

    [Fact]
    public void Both_inputs_after_the_handshake_make_a_stable_snapshot()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);

        machine.ProgramInput(3);
        machine.PreviewInput(4);
        var snapshot = machine.Snapshot();

        Assert.Equal(SwitcherConnection.Connected, snapshot.Connection);
        Assert.Equal(SwitcherPhase.Stable, snapshot.Phase);
        Assert.Equal(3, snapshot.Live);
        Assert.Equal(4, snapshot.Next);
        Assert.Equal([3], snapshot.OnAirInputs);
        Assert.Equal(clock.Now, snapshot.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, snapshot.Age);
        Assert.True(snapshot.IsUsable);
        Assert.Null(snapshot.LastKnown);
    }

    [Fact]
    public void A_transition_reports_in_transition_and_both_inputs_on_air()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);

        machine.TransitionPosition(inTransition: true);
        var snapshot = machine.Snapshot();

        Assert.Equal(SwitcherPhase.InTransition, snapshot.Phase);
        Assert.Equal(3, snapshot.Live);
        Assert.Equal(4, snapshot.Next);
        Assert.Equal([3, 4], snapshot.OnAirInputs);
        Assert.True(snapshot.IsUsable);
    }

    [Fact]
    public void The_end_of_a_transition_waits_for_both_inputs_before_reporting_stable()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);
        machine.TransitionPosition(inTransition: true);

        machine.TransitionPosition(inTransition: false);
        Assert.Equal(SwitcherPhase.InTransition, machine.Snapshot().Phase);

        machine.PreviewInput(3);
        Assert.Equal(SwitcherPhase.InTransition, machine.Snapshot().Phase);

        machine.ProgramInput(4);
        var snapshot = machine.Snapshot();
        Assert.Equal(SwitcherPhase.Stable, snapshot.Phase);
        Assert.Equal(4, snapshot.Live);
        Assert.Equal(3, snapshot.Next);
    }

    [Fact]
    public void Silence_past_the_timeout_discards_live_and_keeps_only_last_known()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);
        var knownAt = clock.Now;

        clock.Advance(Silence + TimeSpan.FromSeconds(1));
        var snapshot = machine.Snapshot();

        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Equal(SwitcherConnection.Disconnected, snapshot.Connection);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
        Assert.Empty(snapshot.OnAirInputs);
        Assert.False(snapshot.IsUsable);
        var lastKnown = Assert.IsType<SwitcherLastKnown>(snapshot.LastKnown);
        Assert.Equal(3, lastKnown.Live);
        Assert.Equal(4, lastKnown.Next);
        Assert.Equal(knownAt, lastKnown.At);
        Assert.Equal(Silence + TimeSpan.FromSeconds(1), snapshot.Age);
    }

    [Fact]
    public void A_packet_resets_the_silence_timer()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);

        clock.Advance(Silence - TimeSpan.FromSeconds(1));
        machine.ObservePacket();
        clock.Advance(Silence - TimeSpan.FromSeconds(1));

        var snapshot = machine.Snapshot();
        Assert.Equal(SwitcherPhase.Stable, snapshot.Phase);
        Assert.Equal(3, snapshot.Live);
    }

    [Fact]
    public void A_socket_failure_discards_live_and_keeps_only_last_known()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);

        machine.Disconnected();
        var snapshot = machine.Snapshot();

        Assert.Equal(SwitcherConnection.Disconnected, snapshot.Connection);
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
        Assert.Equal(3, snapshot.LastKnown?.Live);
        Assert.Equal(4, snapshot.LastKnown?.Next);
    }

    [Fact]
    public void Reconnecting_starts_from_unknown_and_restores_no_cache()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);
        machine.Disconnected();

        machine.BeginConnection();
        var connecting = machine.Snapshot();
        Assert.Null(connecting.Live);
        Assert.Null(connecting.Next);
        Assert.Null(connecting.LastKnown);
        Assert.Null(connecting.UpdatedAt);

        machine.HandshakeAccepted();
        machine.ProgramInput(3);
        var afterHandshake = machine.Snapshot();
        Assert.Equal(SwitcherPhase.Unknown, afterHandshake.Phase);
        Assert.Null(afterHandshake.Live);
        Assert.Null(afterHandshake.Next);
        Assert.Null(afterHandshake.LastKnown);
    }

    [Fact]
    public void Updating_next_after_a_stable_state_keeps_live_unchanged()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);

        machine.PreviewInput(5);
        var snapshot = machine.Snapshot();

        Assert.Equal(3, snapshot.Live);
        Assert.Equal(5, snapshot.Next);
        Assert.Equal([3], snapshot.OnAirInputs);
    }

    [Fact]
    public void Age_is_measured_from_the_last_state_update()
    {
        var clock = new ManualTime();
        var machine = ConnectedMachine(clock);
        machine.ProgramInput(3);
        machine.PreviewInput(4);

        clock.Advance(TimeSpan.FromSeconds(2));
        var snapshot = machine.Snapshot();

        Assert.Equal(TimeSpan.FromSeconds(2), snapshot.Age);
        Assert.Equal(clock.Now - TimeSpan.FromSeconds(2), snapshot.UpdatedAt);
    }

    private static SwitcherStateMachine ConnectedMachine(TimeProvider clock)
    {
        var machine = new SwitcherStateMachine(Silence, clock);
        machine.BeginConnection();
        machine.HandshakeAccepted();
        return machine;
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } =
            new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(TimeSpan by) => Now += by;
    }
}
