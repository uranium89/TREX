using Trex.Application.Identity;

namespace Trex.Governance.Tests.Identity;

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("short", false)]
    [InlineData("password12345", false)]
    [InlineData("operator@example.com1", false)]
    [InlineData("Trex-Harbor-Cobalt-9!", true)]
    public void Policy_accepts_only_strong_non_identifying_passwords(string password, bool expected)
    {
        var result = PasswordPolicy.Validate(password, "operator@example.com", "Operator One");

        Assert.Equal(expected, result.IsValid);
    }

    [Fact]
    public void Policy_errors_do_not_echo_the_password()
    {
        var result = PasswordPolicy.Validate("short", "a@b.c", "A");

        Assert.False(result.IsValid);
        Assert.All(result.Errors, error => Assert.DoesNotContain("short", error));
    }
}