using System.Net;
using System.Net.Sockets;

using Trex.Application.Scope;

namespace Trex.Infrastructure.Scope;

/// <summary>
/// Decision-time DNS resolver with no cache. Every evaluation observes the current DNS
/// answer, and the decision carries that address set to the egress boundary.
/// </summary>
public sealed class DnsScopeResolver : IScopeResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(
        string host,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        if (IPAddress.TryParse(host, out var literal))
        {
            return [Normalize(literal)];
        }

        try
        {
            var addresses = await Dns
                .GetHostAddressesAsync(host, cancellationToken)
                .ConfigureAwait(false);

            return addresses
                .Select(Normalize)
                .Distinct()
                .OrderBy(address => address.ToString(), StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception exception) when (
            exception is SocketException or ArgumentException or InvalidOperationException)
        {
            throw new ScopeResolutionException(host, exception);
        }
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}