using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Scope;

public sealed class WebTargetUrlTests
{
    [Fact]
    public void Http_url_resolves_deterministic_host_port_and_origin()
    {
        var target = WebTargetUrl.Parse("http://thaotinvu.com/");

        Assert.Equal("http", target.Scheme);
        Assert.Equal("thaotinvu.com", target.Host);
        Assert.Equal(80, target.Port);
        Assert.Equal("/", target.BasePath);
        Assert.Equal("http://thaotinvu.com", target.NormalizedOrigin);
        Assert.Equal("http://thaotinvu.com/", target.NormalizedUrl);
        Assert.False(target.IsSecure);
    }

    [Fact]
    public void Https_url_with_explicit_port_and_path_is_normalized()
    {
        var target = WebTargetUrl.Parse("https://Example.com:8443/app");

        Assert.Equal("https", target.Scheme);
        Assert.Equal("example.com", target.Host);
        Assert.Equal(8443, target.Port);
        Assert.Equal("/app", target.BasePath);
        Assert.Equal("https://example.com:8443", target.NormalizedOrigin);
        Assert.Equal("https://example.com:8443/app", target.NormalizedUrl);
        Assert.True(target.IsSecure);
    }

    [Fact]
    public void Https_default_port_is_443_and_omitted_from_the_origin()
    {
        var target = WebTargetUrl.Parse("https://example.com/");

        Assert.Equal(443, target.Port);
        Assert.Equal("https://example.com", target.NormalizedOrigin);
    }

    [Theory]
    [InlineData("http://user:pass@example.com/")]
    [InlineData("http://example.com/#fragment")]
    [InlineData("ftp://example.com/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://*.example.com/")]
    [InlineData("http://münchen.example/")]
    [InlineData("example.com")]
    [InlineData(" ")]
    public void Ambiguous_or_unsafe_urls_are_rejected(string rawUrl)
    {
        Assert.Throws<ArgumentException>(() => WebTargetUrl.Parse(rawUrl));
    }

    [Fact]
    public void Null_url_is_rejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => WebTargetUrl.Parse(null!));
    }

    [Fact]
    public void Overlong_urls_are_rejected()
    {
        var rawUrl = "http://example.com/" + new string('a', WebTargetUrl.MaxLength);

        Assert.Throws<ArgumentException>(() => WebTargetUrl.Parse(rawUrl));
    }

    [Fact]
    public void Loopback_ip_targets_are_supported()
    {
        var ipv4 = WebTargetUrl.Parse("http://127.0.0.1:8080/health");
        Assert.Equal("127.0.0.1", ipv4.Host);
        Assert.Equal(8080, ipv4.Port);
        Assert.Equal("http://127.0.0.1:8080/health", ipv4.NormalizedUrl);

        var ipv6 = WebTargetUrl.Parse("http://[::1]:8080/");
        Assert.Equal("::1", ipv6.Host);
        Assert.Equal("http://[::1]:8080/", ipv6.NormalizedUrl);
    }

    [Fact]
    public void Query_strings_are_not_retained_to_avoid_persisting_sensitive_parameters()
    {
        var target = WebTargetUrl.Parse("https://example.com/login?next=%2Fadmin&token=secret");

        Assert.Equal("https://example.com/login", target.NormalizedUrl);
    }
}