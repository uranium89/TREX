using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Scope;

public sealed class HostIdentityTests
{
    [Theory]
    [InlineData("::ffff:127.0.0.1", "127.0.0.1")]
    [InlineData("64:ff9b::c000:234", "192.0.2.52")] // NAT64
    [InlineData("2002:c000:234::1", "192.0.2.52")] // 6to4
    [InlineData("fe80::1%eth0", "fe80::1")] // zone id stripped
    [InlineData("[::1]", "::1")]
    [InlineData("App.Lab.Example.", "app.lab.example")]
    public void Hosts_are_canonicalized(string input, string expected)
    {
        Assert.Equal(expected, HostIdentity.Normalize(input));
    }

    [Fact]
    public void Encoded_hosts_and_zone_ids_are_rejected_in_scope_rules()
    {
        Assert.Throws<ArgumentException>(
            () => ScopeRule.Create(ScopeListKind.Allow, "app%2elab.example"));
        Assert.Throws<ArgumentException>(
            () => ScopeRule.Create(ScopeListKind.Allow, "fe80::1%eth0"));
    }

    [Fact]
    public void Scope_matching_normalizes_embedded_ipv4_forms()
    {
        var target = ScopeTarget.Create("dual.example", 443);
        var rule = ScopeRule.Create(ScopeListKind.Allow, "192.0.2.52");

        var matched = ScopeMatcher.Match(
            [rule],
            target,
            [System.Net.IPAddress.Parse("64:ff9b::c000:234")]);

        Assert.NotNull(matched);
    }
}