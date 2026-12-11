using System.Net;

using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Scope;

public sealed class ScopeMatcherTests
{
    [Fact]
    public void Exact_domain_matches_only_the_same_host()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "app.lab.example");

        Assert.NotNull(Match(rule, "app.lab.example", 443));
        Assert.Null(Match(rule, "api.lab.example", 443));
        Assert.Null(Match(rule, "app.lab.example.evil.test", 443));
    }

    [Theory]
    [InlineData("a.example.com", true)]
    [InlineData("b.a.example.com", true)]
    [InlineData("example.com", false)]
    [InlineData("evilexample.com", false)]
    [InlineData("example.com.evil.test", false)]
    public void Wildcard_matches_subdomains_only(string host, bool expected)
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "*.example.com");

        var matched = Match(rule, host, 443);

        Assert.Equal(expected, matched is not null);
    }

    [Fact]
    public void Ip_and_cidr_rules_match_resolved_addresses()
    {
        var ipRule = ScopeRule.Create(ScopeListKind.Allow, "10.0.0.5");
        var cidrRule = ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24");

        Assert.NotNull(Match(ipRule, "app.lab.example", 443, "10.0.0.5"));
        Assert.Null(Match(ipRule, "app.lab.example", 443, "10.0.0.6"));
        Assert.NotNull(Match(cidrRule, "app.lab.example", 443, "10.0.0.6"));
        Assert.Null(Match(cidrRule, "app.lab.example", 443, "10.0.1.6"));
    }

    [Theory]
    [InlineData("10.0.0.0", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("10.0.0.255", true)]
    [InlineData("10.0.1.0", false)]
    [InlineData("9.255.255.255", false)]
    public void Cidr_boundaries_are_inclusive(string address, bool expected)
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24");

        var matched = Match(rule, "app.lab.example", 443, address);

        Assert.Equal(expected, matched is not null);
    }

    [Theory]
    [InlineData("2001:db8::1", true)]
    [InlineData("2001:db8:ffff::1", true)]
    [InlineData("2001:db9::1", false)]
    [InlineData("192.0.2.1", false)]
    public void Ipv6_cidr_matching_respects_family_and_prefix(string address, bool expected)
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "2001:db8::/32");

        var matched = Match(rule, "app.lab.example", 443, address);

        Assert.Equal(expected, matched is not null);
    }

    [Fact]
    public void Ipv4_mapped_addresses_normalize_to_ipv4()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "10.0.0.5");

        var matched = Match(rule, "app.lab.example", 443, "::ffff:10.0.0.5");

        Assert.NotNull(matched);
    }

    [Fact]
    public void Port_range_limits_matching()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "app.lab.example", PortRange.Create(443, 443));

        Assert.NotNull(Match(rule, "app.lab.example", 443));
        Assert.Null(Match(rule, "app.lab.example", 80));
    }

    [Fact]
    public void Wildcard_rule_never_matches_an_ip_literal()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "*.example.com");
        var target = ScopeTarget.Create("10.0.0.5", 443);

        Assert.Null(ScopeMatcher.Match([rule], target, [IPAddress.Parse("10.0.0.5")]));
    }

    [Fact]
    public void First_matching_rule_is_returned_in_order()
    {
        var first = ScopeRule.Create(ScopeListKind.Allow, "app.lab.example");
        var second = ScopeRule.Create(ScopeListKind.Allow, "*.lab.example");

        var matched = ScopeMatcher.Match(
            [first, second],
            ScopeTarget.Create("app.lab.example", 443),
            [IPAddress.Parse("10.0.0.5")]);

        Assert.Same(first, matched);
    }

    [Theory]
    [InlineData("https://app.example")]
    [InlineData("app.example/path")]
    [InlineData("*.example.com")]
    [InlineData("10.0.0.0/24")]
    [InlineData("app_example")]
    public void Target_rejects_ambiguous_representations(string host)
    {
        Assert.Throws<ArgumentException>(() => ScopeTarget.Create(host, 443));
    }

    [Fact]
    public void Random_non_matching_hosts_are_denied()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "*.lab.example");
        var random = new Random(16);

        for (var index = 0; index < 500; index++)
        {
            var host = $"host{random.Next(0, 100000)}.example.test";
            var matched = Match(rule, host, 443);
            Assert.Null(matched);
        }
    }

    private static ScopeRule? Match(
        ScopeRule rule,
        string host,
        int port,
        string? resolvedAddress = null)
    {
        var target = ScopeTarget.Create(host, port);
        var addresses = resolvedAddress is null
            ? []
            : new[] { IPAddress.Parse(resolvedAddress) };
        return ScopeMatcher.Match([rule], target, addresses);
    }
}