using Trex.Infrastructure.Observability;

namespace Trex.Observability.Tests;

public sealed class SensitiveDataRedactorTests
{
    [Fact]
    public void Redacts_secret_assignments_and_bearer_tokens()
    {
        const string input =
            "login password=hunter2 token: abc123 Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.signature";

        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", redacted, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.RedactedValue, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redacts_known_provider_tokens()
    {
        const string input =
            "github=ghp_abcdefghijklmnopqrstuvwxyz0123456789 aws=AKIAIOSFODNN7EXAMPLE";

        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redacts_personal_data_shapes()
    {
        const string input =
            "contact user@example.com ssn 123-45-6789 card 4111111111111111";

        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("user@example.com", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("123-45-6789", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("4111111111111111", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password")]
    [InlineData("client_secret")]
    [InlineData("Authorization")]
    [InlineData("api_key")]
    [InlineData("cookie")]
    [InlineData("response_body")]
    [InlineData("target_url")]
    [InlineData("tool_output")]
    [InlineData("email")]
    [InlineData("ssn")]
    [InlineData("credit_card")]
    [InlineData("phone")]
    public void Redacts_sensitive_and_target_derived_attribute_keys(string key)
    {
        var redacted = SensitiveDataRedactor.RedactValue(key, "sensitive value");

        Assert.Equal(SensitiveDataRedactor.RedactedValue, redacted);
    }

    [Fact]
    public void Preserves_non_sensitive_values()
    {
        Assert.Equal("abc-123", SensitiveDataRedactor.RedactValue("request_id", "abc-123"));
        Assert.Equal("service started", SensitiveDataRedactor.Redact("service started"));
    }
}