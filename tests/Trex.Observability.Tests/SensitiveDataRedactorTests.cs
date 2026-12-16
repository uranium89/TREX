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

    [Theory]
    [InlineData("""{"password":"hunter2"}""", "hunter2")]
    [InlineData("""{"access_token":"abc123"}""", "abc123")]
    [InlineData("""{"client_secret":"s3cr3t-value"}""", "s3cr3t-value")]
    public void Json_quoted_keys_are_redacted(string input, string secret)
    {
        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Authorization_credentials_are_redacted()
    {
        const string input = "Authorization: Basic dXNlcjpwYXNzd29yZA==";

        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("dXNlcjpwYXNzd29yZA==", redacted, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.RedactedValue, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_cookie_in_a_header_is_redacted()
    {
        const string input = "Cookie: first=one; second=two; third=three";

        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("second=two", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("third=three", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactBody_walks_json_by_key_regardless_of_content_type()
    {
        const string input =
            """{"user":{"name":"Ana","password":"hunter2"},"access_token":"abc123","items":[{"token":"t0k3n"}]}""";

        var redacted = SensitiveDataRedactor.RedactBody(input);

        Assert.NotNull(redacted);
        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("t0k3n", redacted, StringComparison.Ordinal);
        Assert.Contains("Ana", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactBody_falls_back_to_text_for_non_json()
    {
        var redacted = SensitiveDataRedactor.RedactBody("password=hunter2 plain text");

        Assert.NotNull(redacted);
        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Preserves_non_sensitive_values()
    {
        Assert.Equal("abc-123", SensitiveDataRedactor.RedactValue("request_id", "abc-123"));
        Assert.Equal("service started", SensitiveDataRedactor.Redact("service started"));
    }
}