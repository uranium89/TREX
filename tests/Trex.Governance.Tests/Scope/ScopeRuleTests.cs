using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Scope;

public sealed class ScopeRuleTests
{
    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("10.0.0.0/7")]
    [InlineData("::/0")]
    [InlineData("2001:db8::/15")]
    [InlineData("*.com")]
    [InlineData("*.localhost")]
    [InlineData("*.co.uk")]
    public void Over_broad_patterns_are_rejected(string pattern)
    {
        Assert.Throws<ArgumentException>(() => ScopeRule.Create(ScopeListKind.Allow, pattern));
    }

    [Theory]
    [InlineData("10.0.0.0/8")]
    [InlineData("2001:db8::/16")]
    [InlineData("*.example.com")]
    [InlineData("*.lab.example.co.uk")]
    public void Bounded_patterns_are_accepted(string pattern)
    {
        _ = ScopeRule.Create(ScopeListKind.Allow, pattern);
    }

    [Fact]
    public void Broad_ranges_require_an_explicit_override()
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, "0.0.0.0/0", allowBroadRange: true);

        Assert.Equal("0.0.0.0/0", rule.Pattern);
    }
}