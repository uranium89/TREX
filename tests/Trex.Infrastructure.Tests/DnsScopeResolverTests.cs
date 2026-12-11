using System.Net;

using Trex.Application.Scope;
using Trex.Infrastructure.Scope;

namespace Trex.Infrastructure.Tests;

public sealed class DnsScopeResolverTests
{
    [Fact]
    public async Task Ip_literal_is_returned_without_dns()
    {
        var resolver = new DnsScopeResolver();

        var addresses = await resolver.ResolveAsync("10.0.0.5");

        Assert.Equal([IPAddress.Parse("10.0.0.5")], addresses);
    }

    [Fact]
    public async Task Ipv4_mapped_literal_is_normalized()
    {
        var resolver = new DnsScopeResolver();

        var addresses = await resolver.ResolveAsync("::ffff:10.0.0.5");

        Assert.Equal([IPAddress.Parse("10.0.0.5")], addresses);
    }

    [Fact]
    public async Task Invalid_host_fails_closed()
    {
        var resolver = new DnsScopeResolver();

        await Assert.ThrowsAsync<ScopeResolutionException>(
            () => resolver.ResolveAsync("not a host name"));
    }
}