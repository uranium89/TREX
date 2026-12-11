using Trex.Domain.Audit;

namespace Trex.Governance.Tests.Audit;

public sealed class AuditRedactorTests
{
    [Theory]
    [InlineData("Authorization: Bearer abc.def.ghi", "Authorization=[REDACTED]")]
    [InlineData("request header Bearer abc.def.ghi", "Bearer [REDACTED]")]
    [InlineData("password=hunter2; user=bob", "password=[REDACTED]; user=bob")]
    [InlineData("api_key=super-secret-value", "api_key=[REDACTED]")]
    [InlineData("session-id=12345", "session-id=[REDACTED]")]
    [InlineData("token: github_pat_12345678901234567890", "token=[REDACTED]")]
    [InlineData("AKIAIOSFODNN7EXAMPLE", "[REDACTED]")]
    public void Redacts_common_credential_forms(string input, string expected)
    {
        var redacted = AuditRedactor.Redact(input);

        Assert.Contains(expected, redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-value", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abc.def.ghi", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Leaves_ordinary_text_unchanged()
    {
        const string text = "Scope denied for 10.0.0.5:443; target is outside the approved range.";

        Assert.Equal(text, AuditRedactor.Redact(text));
    }
}