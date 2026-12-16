using Trex.Application.Security;

namespace Trex.Api.Tests;

public sealed class OutboundUrlGuardTests
{
    [Theory]
    [InlineData("http://100.64.0.1/")] // carrier-grade NAT
    [InlineData("http://198.18.0.1/")] // benchmarking range
    [InlineData("http://[fc00::1]/")] // IPv6 unique-local
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://10.1.2.3/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://169.254.169.254/")] // link-local / metadata
    public async Task Non_public_addresses_are_blocked(string url)
    {
        var (allowed, _) = await OutboundUrlGuard.CheckAsync(url);

        Assert.False(allowed);
    }

    [Fact]
    public async Task Invalid_or_credentialed_urls_are_blocked()
    {
        Assert.False((await OutboundUrlGuard.CheckAsync("ftp://example.com/")).Allowed);
        Assert.False((await OutboundUrlGuard.CheckAsync("http://user:pass@example.com/")).Allowed);
        Assert.False((await OutboundUrlGuard.CheckAsync("not-a-url")).Allowed);
    }

    [Fact]
    public async Task Public_address_is_allowed()
    {
        var (allowed, detail) = await OutboundUrlGuard.CheckAsync("https://93.184.216.34/");

        Assert.True(allowed, detail);
    }
}