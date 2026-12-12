using Trex.Application.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class ArgvPrefixMatcherTests
{
    [Theory]
    [InlineData("[\"git\", \"status\"]", "git status --short", true)]
    [InlineData("[\"nmap\", \"-sV\"]", "nmap -sV app.lab.example", true)]
    [InlineData("[\"git\", \"status\"]", "git -C /tmp status", false)]
    [InlineData("[\"git\", \"status\"]", "git status; rm -rf /", false)]
    [InlineData("[\"git\", \"status\"]", "git status | cat", false)]
    [InlineData("[\"git\", \"status\"]", "$(git status)", false)]
    [InlineData("[\"git\", \"status\"]", "bash -c \"git status\"", false)]
    [InlineData("[\"git\", \"status\"]", "sh -c 'git status'", false)]
    [InlineData("[\"env\", \"git\"]", "env git status", false)]
    public void Argv_prefix_rules_reject_shell_bypasses(
        string pattern,
        string command,
        bool expected)
    {
        var matched = ArgvPrefixMatcher.Matches(pattern, command, out var reason);

        Assert.Equal(expected, matched);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void Invalid_patterns_are_rejected()
    {
        Assert.False(ArgvPrefixMatcher.TryValidate("not-json", out _, out _));
        Assert.False(ArgvPrefixMatcher.TryValidate("[]", out _, out _));
        Assert.False(ArgvPrefixMatcher.TryValidate(
            "[\"git\", \"status\", \"a\", \"b\", \"c\", \"d\", \"e\", \"f\", \"g\"]",
            out _,
            out _));
        Assert.False(ArgvPrefixMatcher.TryValidate("[\"bash\", \"-c\"]", out _, out _));
        Assert.False(ArgvPrefixMatcher.TryValidate("[\"git\", \"status;rm\"]", out _, out _));
    }
}