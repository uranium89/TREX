using System.Net;
using System.Net.Sockets;

namespace Trex.Domain.Scope;

/// <summary>
/// Shared classification of addresses that must never be reached by outbound traffic
/// (scope egress and connector/LLM URL checks alike) unless an explicit rule names them.
/// </summary>
public static class PublicAddress
{
    /// <summary>
    /// True only for globally routable addresses. Loopback, link-local (including cloud
    /// metadata), private, carrier-grade NAT, benchmarking, unspecified, multicast and
    /// IPv6 unique-local ranges are not public.
    /// </summary>
    public static bool IsPubliclyRoutable(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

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
                || (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0)
                || bytes[0] >= 224 // multicast and reserved
                || bytes[0] == 127
                || bytes[0] == 0);
        }

        // fc00::/7 is the IPv6 unique-local space; ff00::/8 is multicast.
        return !(address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6Multicast
            || (bytes[0] & 0xfe) == 0xfc
            || address.Equals(IPAddress.IPv6Loopback));
    }
}