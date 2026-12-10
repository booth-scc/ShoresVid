using System.Net;
using System.Net.Sockets;

namespace ShoresVid.Core.Configuration;

/// <summary>
/// Syntax-only host validation. No DNS or network lookup happens: the app must start offline
/// and point at an unreachable switcher without hanging or guessing.
/// </summary>
public static class HostSyntax
{
    public static bool IsValid(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host != host.Trim())
        {
            return false;
        }

        // An all-digits-and-dots string must be a canonical dotted IPv4 address. IPAddress.TryParse
        // otherwise accepts legacy shorthand such as "192.168.10", which is a typo here.
        if (host.All(character => char.IsAsciiDigit(character) || character == '.'))
        {
            return IPAddress.TryParse(host, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetwork &&
                   address.ToString() == host;
        }

        if (host.Contains(':', StringComparison.Ordinal))
        {
            return IPAddress.TryParse(host, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        return IsDnsName(host);
    }

    private static bool IsDnsName(string name)
    {
        if (name.Length > 253)
        {
            return false;
        }

        var labels = name.Split('.');
        foreach (var label in labels)
        {
            if (label.Length == 0 || label.Length > 63)
            {
                return false;
            }

            if (label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            if (!label.All(character =>
                    char.IsAsciiLetterOrDigit(character) || character == '-'))
            {
                return false;
            }
        }

        // Every label being numeric was handled above as a malformed IPv4 address.
        return true;
    }
}
