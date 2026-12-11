using System.Net;
using System.Net.Sockets;
using ShoresVid.Core.Configuration;
using ShoresVid.Core.Logging;
using ShoresVid.Core.Switcher;

namespace ShoresVid.Core.Tests.Switcher;

public class AtemSwitcherTests
{
    [Fact]
    public async Task Connects_handshakes_and_reports_the_program_and_preview_inputs()
    {
        await using var simulator = new SimulatedAtem();
        var log = new RecordingLog();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), log);

        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        var snapshot = switcher.Current;
        Assert.Equal(SwitcherConnection.Connected, snapshot.Connection);
        Assert.Equal(3, snapshot.Live);
        Assert.Equal(4, snapshot.Next);
        Assert.Equal([3], snapshot.LiveInputs);
        Assert.True(snapshot.IsUsable);
        Assert.Equal(1, simulator.HandshakeCount);
        Assert.True(log.Contains("switcher.connected", LogLevel.Information));
    }

    [Fact]
    public async Task A_cut_swaps_Live_and_Next()
    {
        // A Cut puts Next on Live and the outgoing Live on Next. The operator screen binds its
        // controls to Next, so this swap is the fact that makes the Live confirmation reachable
        // only while Next and Live name the same Camera (see GLOSSARY: Cut).
        await using var simulator = new SimulatedAtem();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Stable, Live: 3, Next: 4 },
            "the initial Live and Next");

        simulator.SendProgram(4);
        simulator.SendPreview(3);

        await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Stable, Live: 4, Next: 3 },
            "the swapped buses after a Cut");
        Assert.Equal([4], switcher.Current.LiveInputs);
    }

    [Fact]
    public async Task Adopts_the_session_id_from_the_first_state_packet_when_the_hello_echoes_the_temporary_id()
    {
        await using var simulator = new SimulatedAtem { EchoTemporarySessionIdInHello = true };
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());

        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state after adopting the assigned session id");

        Assert.Equal(3, switcher.Current.Live);
        Assert.Equal(4, switcher.Current.Next);
        Assert.Equal(1, simulator.HandshakeCount);
    }

    [Fact]
    public async Task A_program_change_moves_live_without_moving_next()
    {
        await using var simulator = new SimulatedAtem();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.SendProgram(5);
        await Eventually.Until(
            () => switcher.Current.Live == 5,
            "the new program input");

        Assert.Equal(4, switcher.Current.Next);
        Assert.Equal([5], switcher.Current.LiveInputs);
    }

    [Fact]
    public async Task A_state_change_raises_Changed_with_the_current_snapshot()
    {
        await using var simulator = new SimulatedAtem();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());
        var changed = new TaskCompletionSource<SwitcherSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        switcher.Changed += (_, snapshot) =>
        {
            if (snapshot is { Phase: SwitcherPhase.Stable, Live: 5 })
            {
                changed.TrySetResult(snapshot);
            }
        };

        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.SendProgram(5);

        var observed = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, observed.Live);
        Assert.Equal(4, observed.Next);
        Assert.Equal([5], observed.LiveInputs);
    }

    [Fact]
    public async Task A_transition_reports_both_the_outgoing_and_incoming_inputs_on_air()
    {
        await using var simulator = new SimulatedAtem();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.SendTransition(true);
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.InTransition,
            "an in-transition state");
        Assert.Equal([3, 4], switcher.Current.LiveInputs);

        simulator.SendTransition(false);
        simulator.SendPreview(3);
        simulator.SendProgram(4);
        await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Stable, Live: 4, Next: 3 },
            "the swapped inputs after the transition");
        Assert.Equal([4], switcher.Current.LiveInputs);
    }

    [Fact]
    public async Task Silence_moves_to_unknown_and_keeps_the_last_values_only_as_stale()
    {
        await using var simulator = new SimulatedAtem();
        var log = new RecordingLog();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), log);
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.Silent = true;
        var silent = await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Unknown, LastKnown: not null }
                ? switcher.Current
                : null,
            "the state to become unknown after silence");

        Assert.Null(silent.Live);
        Assert.Null(silent.Next);
        Assert.Empty(silent.LiveInputs);
        Assert.False(silent.IsUsable);
        Assert.Equal(3, silent.LastKnown!.Live);
        Assert.Equal(4, silent.LastKnown.Next);
        await Eventually.Until(
            () => log.Contains("switcher.disconnected", LogLevel.Warning),
            "a disconnection warning");
    }

    [Fact]
    public async Task A_malformed_packet_is_ignored_with_a_warning_and_does_not_move_state()
    {
        await using var simulator = new SimulatedAtem();
        var log = new RecordingLog();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), log);
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.SendMalformed([0x01, 0x02, 0x03]);
        await Eventually.Until(
            () => log.Contains("switcher.malformed-packet", LogLevel.Warning),
            "a malformed-packet warning");

        var snapshot = switcher.Current;
        Assert.Equal(SwitcherPhase.Stable, snapshot.Phase);
        Assert.Equal(3, snapshot.Live);
        Assert.Equal(4, snapshot.Next);
    }

    [Fact]
    public async Task A_truncated_state_command_is_ignored_with_a_warning_and_does_not_move_state()
    {
        await using var simulator = new SimulatedAtem();
        var log = new RecordingLog();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), log);
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.SendTruncatedProgram();
        await Eventually.Until(
            () => log.Contains("switcher.malformed-packet", LogLevel.Warning),
            "a malformed-command warning");

        var snapshot = switcher.Current;
        Assert.Equal(SwitcherPhase.Stable, snapshot.Phase);
        Assert.Equal(3, snapshot.Live);
        Assert.Equal(4, snapshot.Next);
    }

    [Fact]
    public async Task A_reconnect_restarts_from_unknown_and_restores_no_cached_values()
    {
        await using var simulator = new SimulatedAtem();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), new RecordingLog());
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        simulator.Silent = true;
        await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Unknown, LastKnown: not null },
            "the state to become unknown after silence");

        simulator.AutoDumpProgramOnly = true;
        simulator.Silent = false;
        await Eventually.Until(
            () => switcher.Current.Connection == SwitcherConnection.Connected &&
                  simulator.HandshakeCount >= 2,
            "the reconnected handshake");

        var reconnected = switcher.Current;
        Assert.Equal(SwitcherPhase.Unknown, reconnected.Phase);
        Assert.Null(reconnected.Live);
        Assert.Null(reconnected.Next);
        Assert.Null(reconnected.LastKnown);

        simulator.SendPreview(4);
        await Eventually.Until(
            () => switcher.Current is { Phase: SwitcherPhase.Stable, Live: 3, Next: 4 },
            "a fresh state after the reconnect");
    }

    [Fact]
    public async Task Stopping_closes_the_session_and_logs_it()
    {
        await using var simulator = new SimulatedAtem();
        var log = new RecordingLog();
        await using var switcher = new AtemSwitcher(Options(simulator.Port), log);
        switcher.Start();
        await Eventually.Until(
            () => switcher.Current.Phase == SwitcherPhase.Stable,
            "a stable switcher state");

        await switcher.StopAsync();

        Assert.Equal(SwitcherConnection.Disconnected, switcher.Current.Connection);
        Assert.Equal(SwitcherPhase.Unknown, switcher.Current.Phase);
        Assert.True(log.Contains("switcher.stopped", LogLevel.Information));

        await switcher.StopAsync();
    }

    [Fact]
    public async Task An_unreachable_switcher_never_reports_live_or_next()
    {
        var log = new RecordingLog();
        var port = FreeLoopbackPort();
        await using var switcher = new AtemSwitcher(Options(port), log);

        switcher.Start();
        await Eventually.Until(
            () => log.Contains("switcher.disconnected", LogLevel.Warning),
            "the unreachable switcher to be reported");

        var snapshot = switcher.Current;
        Assert.Equal(SwitcherPhase.Unknown, snapshot.Phase);
        Assert.False(snapshot.IsUsable);
        Assert.Null(snapshot.Live);
        Assert.Null(snapshot.Next);
        Assert.Empty(snapshot.LiveInputs);
    }

    [Fact]
    public void The_switcher_config_supplies_the_host_and_port()
    {
        var options = AtemSwitcherOptions.FromConfig(new SwitcherConfig("192.168.10.159", 9911));

        Assert.Equal("192.168.10.159", options.Host);
        Assert.Equal(9911, options.Port);
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    private static AtemSwitcherOptions Options(int port) => new()
    {
        Host = "127.0.0.1",
        Port = port,
        ConnectTimeout = TimeSpan.FromSeconds(1),
        SilenceTimeout = TimeSpan.FromSeconds(1),
        KeepAliveInterval = TimeSpan.FromMilliseconds(200),
        InitialReconnectDelay = TimeSpan.FromMilliseconds(100),
        MaxReconnectDelay = TimeSpan.FromMilliseconds(400),
    };
}
