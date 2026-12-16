using System.Net;
using System.Net.Sockets;

namespace Trex.Application.Security;

public static class OutboundUrlGuard
{
    public static async Task<(bool Allowed, string Detail)> CheckAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return (false, "URL must be an absolute http(s) URL.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return (false, "URL credentials are not allowed.");
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(uri.Host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken);
            }
            catch (SocketException)
            {
                return (false, "Host could not be resolved.");
            }
        }

        if (addresses.Length == 0)
        {
            return (false, "Host resolved to no addresses.");
        }

        var blocked = addresses.FirstOrDefault(address => !IsPublic(address));
        return blocked is null
            ? (true, "Endpoint resolves only to public addresses.")
            : (false, $"Endpoint resolves to a blocked address ({blocked}).");
    }

    private static bool IsPublic(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                || (bytes[0] == 198 && bytes[1] is 18 or 19)
                || bytes[0] == 127
                || bytes[0] == 0);
        }

        // fc00::/7 is the IPv6 unique-local space.
        return !(address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || (bytes[0] & 0xfe) == 0xfc
            || address.Equals(IPAddress.IPv6Loopback));
    }
}