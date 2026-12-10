using System.Net;
using System.Net.Sockets;

namespace ShoresVid.Core.Cameras.Visca;

/// <summary>
/// The socket seam below the transport: one datagram out, one datagram in. It exists so the
/// transport's pacing, correlation and offline logic can be tested without a camera, and so the
/// real implementation can be swapped for a UDP loopback server.
/// </summary>
internal interface IViscaDatagramLink : IDisposable
{
    /// <summary>Resolves the camera and opens the socket. Called once; may throw, and does.</summary>
    Task OpenAsync(CancellationToken cancellationToken);

    Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken);

    /// <summary>Waits for one datagram; only cancellation ends the wait.</summary>
    Task<byte[]> ReceiveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Closes the socket without ending the link's life, so a later <see cref="OpenAsync"/> creates
    /// a fresh one after a receive error. Connected UDP sockets can be poisoned by an ICMP error;
    /// the transport reopens rather than spinning on a dead socket.
    /// </summary>
    void Close();
}

/// <summary>
/// UDP 52381, connected to one camera address so datagrams from anything else are not delivered.
/// Resolution and socket creation happen in <see cref="OpenAsync"/> so a missing camera is a
/// state transition, never a constructor exception.
/// </summary>
internal sealed class UdpViscaDatagramLink : IViscaDatagramLink
{
    public const int ViscaPort = 52381;

    private readonly string _host;
    private readonly int _port;
    private UdpClient? _client;

    public UdpViscaDatagramLink(string host, int port = ViscaPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "A UDP port must be 1-65535.");
        }

        _host = host;
        _port = port;
    }

    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        if (_client is not null)
        {
            return;
        }

        var address = IPAddress.TryParse(_host, out var literal)
            ? literal
            : (await Dns.GetHostAddressesAsync(_host, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault();

        if (address is null)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        var client = new UdpClient(address.AddressFamily);
        try
        {
            client.Connect(address, _port);
        }
        catch
        {
            client.Dispose();
            throw;
        }

        _client = client;
    }

    public Task SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken)
    {
        var client = _client ?? throw new InvalidOperationException("The VISCA link was not opened.");
        return client.SendAsync(datagram, cancellationToken).AsTask();
    }

    public async Task<byte[]> ReceiveAsync(CancellationToken cancellationToken)
    {
        var client = _client ?? throw new InvalidOperationException("The VISCA link was not opened.");
        var result = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        return result.Buffer;
    }

    public void Close() => Interlocked.Exchange(ref _client, null)?.Dispose();

    public void Dispose() => Close();
}
