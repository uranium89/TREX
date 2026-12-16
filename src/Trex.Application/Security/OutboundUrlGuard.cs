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

    private static bool IsPublic(IPAddress address) =>
        Trex.Domain.Scope.PublicAddress.IsPubliclyRoutable(address);
}