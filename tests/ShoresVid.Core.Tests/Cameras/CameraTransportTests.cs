using ShoresVid.Core.Cameras;
using ShoresVid.Core.Cameras.Visca;

namespace ShoresVid.Core.Tests.Cameras;

/// <summary>
/// The transport's behaviour against a camera that never touches a wire. Every test names a rule
/// from ticket #12: pacing, the queue, retry, stop, polls and the offline state.
/// </summary>
public class CameraTransportTests
{
    [Fact]
    public async Task An_absolute_move_is_sent_sequenced_and_reported_completed()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.MoveToAsync(panCounts: 0x03E8, tiltCounts: 0x012C, panSpeed: 10, tiltSpeed: 10);

        Assert.True(result.Succeeded, result.ToString());

        var command = Assert.Single(camera.Commands);
        Assert.Equal(
            Hex("81 01 06 02 0A 0A 00 03 0E 08 00 01 02 0C FF"),
            command.Payload);
        Assert.Equal(0x03E8, camera.Pan);
        Assert.Equal(0x012C, camera.Tilt);
        Assert.Equal(CameraConnectionState.Online, transport.State);
    }

    [Fact]
    public async Task An_absolute_zoom_is_its_own_documented_command()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        var result = await transport.ZoomToAsync(zoomCounts: 0x4000);

        Assert.True(result.Succeeded, result.ToString());
        var command = Assert.Single(camera.Commands);
        Assert.Equal(Hex("81 01 04 47 04 00 00 00 FF"), command.Payload);
        Assert.Equal(0x4000, camera.Zoom);
    }

    [Fact]
    public async Task Every_command_carries_a_distinct_sequence_number()
    {
        var camera = new FakeViscaCamera();
        await using var transport = Create(camera);

        await transport.MoveToAsync(1, 2);
        await transport.MoveToAsync(3, 4);

        var sequences = camera.Commands.Select(command => command.Sequence).ToArray();
        Assert.Equal(sequences.Length, sequences.Distinct().Count());
    }

    private static ViscaCameraTransport Create(FakeViscaCamera camera, RecordingLog? log = null) =>
        new(
            cameraId: "cam-1",
            link: camera,
            log: log ?? new RecordingLog(),
            options: new ViscaCameraOptions
            {
                AckTimeout = TimeSpan.FromMilliseconds(60),
                CompletionTimeout = TimeSpan.FromMilliseconds(120),
                CommandPacing = TimeSpan.FromMilliseconds(10),
                PollInterval = TimeSpan.FromMilliseconds(20),
                ReconnectBackoffInitial = TimeSpan.FromMilliseconds(20),
                ReconnectBackoffMax = TimeSpan.FromMilliseconds(50),
            });

    private static byte[] Hex(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Convert.ToByte(part, 16))
            .ToArray();
}
