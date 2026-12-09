using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ShoresVid.FramingController.Calibration;

namespace ShoresVid.FramingController.Drive;

/// <summary>
/// Where a drive-mode datagram goes. Implementations must not be constructed in tests against a real
/// address: the only sink the tests use is <see cref="RecordingViscaSink"/>, which sends nothing.
/// </summary>
public interface IViscaSink
{
    string Name { get; }

    /// <summary>True when datagrams leave this process.</summary>
    bool IsLive { get; }

    void Send(ReadOnlySpan<byte> datagram);
}

/// <summary>VISCA-over-IP framing: 8-byte header, type byte, big-endian length, big-endian sequence.</summary>
public static class ViscaDatagram
{
    public const int HeaderLength = 8;

    public static byte[] Command(ReadOnlySpan<byte> payload, uint sequence) =>
        Frame(0x00, payload, sequence);

    public static byte[] Frame(byte type, ReadOnlySpan<byte> payload, uint sequence)
    {
        var datagram = new byte[HeaderLength + payload.Length];
        datagram[0] = 0x01;
        datagram[1] = type;
        datagram[2] = (byte)(payload.Length >> 8);
        datagram[3] = (byte)payload.Length;
        datagram[4] = (byte)(sequence >> 24);
        datagram[5] = (byte)(sequence >> 16);
        datagram[6] = (byte)(sequence >> 8);
        datagram[7] = (byte)sequence;
        payload.CopyTo(datagram.AsSpan(HeaderLength));
        return datagram;
    }
}

/// <summary>
/// The default sink: it records every datagram and can print it, but sends nothing. The overlay runs
/// with this unless drive mode was both requested and allowed.
/// </summary>
public sealed class RecordingViscaSink : IViscaSink
{
    private readonly List<byte[]> _sent = [];

    public string Name => "recording sink (no socket; nothing is sent)";

    public bool IsLive => false;

    public IReadOnlyList<byte[]> Sent => _sent;

    public void Send(ReadOnlySpan<byte> datagram) => _sent.Add(datagram.ToArray());

    public static string Hex(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(bytes.Length * 3);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0) builder.Append(' ');
            builder.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}

/// <summary>UDP to the camera's VISCA port. Never constructed by a test, and only when drive is allowed.</summary>
public sealed class UdpViscaSink : IViscaSink, IDisposable
{
    public const int ViscaPort = 52381;

    private readonly UdpClient _client;

    public UdpViscaSink(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address))
        {
            throw new ArgumentException($"'{ip}' is not an IP address.", nameof(ip));
        }

        _client = new UdpClient(address.AddressFamily);
        _client.Connect(address, ViscaPort);
        Name = $"UDP {ip}:{ViscaPort} (commands are sent; nothing is read back)";
    }

    public string Name { get; }

    public bool IsLive => true;

    public void Send(ReadOnlySpan<byte> datagram)
    {
        var bytes = datagram.ToArray();
        _client.Send(bytes, bytes.Length);
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>
/// The guarded drive path: encodes the controller's pan/tilt velocity and absolute zoom into VISCA
/// datagrams and hands them to a sink.
///
/// It refuses to exist unless drive mode was explicitly requested, a calibration file was loaded, and
/// that camera's measured fields are all present — including the position space and the observed
/// direction of the zoom axis. A placeholder calibration is enough to draw an overlay and tune a
/// rule, and never enough to move a lens. **Nothing here has been run against a camera.**
/// </summary>
public sealed class ViscaDrive
{
    private uint _sequence;

    private ViscaDrive(string cameraId, string ip, IViscaSink sink)
    {
        CameraId = cameraId;
        Ip = ip;
        Sink = sink;
    }

    public string CameraId { get; }

    public string Ip { get; }

    public IViscaSink Sink { get; }

    /// <summary>The datagrams sent so far, for the overlay's trace. Empty for a UDP sink.</summary>
    public IReadOnlyList<byte[]> Sent => Sink is RecordingViscaSink recording ? recording.Sent : [];

    /// <summary>
    /// Returns the drive path, or null with the reason it refused. The reason is meant to be printed
    /// verbatim: it names the file, the camera and every missing field.
    ///
    /// <paramref name="udpSinkFactory"/> is only invoked after every check has passed, so a refused
    /// `--drive` never even constructs a socket. Without it the sink is
    /// <see cref="RecordingViscaSink"/>, which records and sends nothing.
    /// </summary>
    public static (ViscaDrive? Drive, string Reason) TryCreate(
        CalibrationSet set,
        string cameraId,
        bool driveRequested,
        Func<string, IViscaSink>? udpSinkFactory = null)
    {
        if (!driveRequested)
        {
            return (null, "drive mode is off: pass --drive to send anything, and only to a measured camera");
        }

        if (set.Source == CalibrationSource.MissingFile)
        {
            return (null, $"refusing to drive {cameraId}: calibration/{Path.GetFileName(CalibrationSet.DefaultRelativePath)} was not found");
        }

        var camera = set.Cameras.FirstOrDefault(c =>
            string.Equals(c.Id, cameraId, StringComparison.OrdinalIgnoreCase));
        if (camera is null)
        {
            return (null, $"refusing to drive {cameraId}: it is not in {set.FilePath}");
        }

        if (camera.Fixed)
        {
            return (null, $"refusing to drive {cameraId}: it is a fixed camera with no pan, tilt or zoom");
        }

        if (!camera.CanDrive)
        {
            return (null, $"refusing to drive {cameraId}: {camera.DescribeReadiness()}");
        }

        if (string.IsNullOrWhiteSpace(camera.Ip))
        {
            return (null, $"refusing to drive {cameraId}: the calibration file has no IP address for it");
        }

        var sink = udpSinkFactory?.Invoke(camera.Ip) ?? new RecordingViscaSink();
        return (new ViscaDrive(camera.Id, camera.Ip, sink), $"drive mode: {sink.Name}, camera {camera.Id} at {camera.Ip}");
    }

    /// <summary>Sends this tick's pan/tilt velocity and absolute zoom commands.</summary>
    public void Send(FramingCommand command)
    {
        Sink.Send(ViscaDatagram.Command(command.Visca.ToBytes(), ++_sequence));
        Sink.Send(ViscaDatagram.Command(command.ViscaZoom.ToBytes(), ++_sequence));
    }

    /// <summary>
    /// Sends the explicit pan/tilt stop and nothing else. Used whenever the loop abandons a move —
    /// pause, reset, window close — because "no command" leaves a velocity-driven head moving. Zoom is
    /// absolute and has already stopped.
    /// </summary>
    public void SendStop() =>
        Sink.Send(ViscaDatagram.Command(ViscaVelocityCommand.StopBytes, ++_sequence));
}
