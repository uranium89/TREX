using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Trex.Infrastructure.Observability;

/// <summary>
/// Redacts credentials, secrets, and target-derived data from log messages and structured
/// attributes. Redaction is intentionally aggressive: keeping a sensitive value out of a
/// log is safer than making it useful for debugging.
/// </summary>
public static partial class SensitiveDataRedactor
{
    public const string RedactedValue = "[REDACTED]";

    private static readonly string[] SensitiveKeyFragments =
    [
        "password",
        "passwd",
        "secret",
        "token",
        "api_key",
        "apikey",
        "authorization",
        "cookie",
        "credential",
        "private_key",
        "session_id",
        "email",
        "ssn",
        "social_security",
        "credit_card",
        "card_number",
        "date_of_birth",
        "dob",
        "phone"
    ];

    private static readonly string[] TargetDerivedKeyFragments =
    [
        "target",
        "request_body",
        "response_body",
        "http_body",
        "tool_output",
        "tool_result",
        "raw_output",
        "evidence",
        "payload",
        "content_body"
    ];

    /// <summary>Redacts a structured attribute value based on its key and content.</summary>
    public static object? RedactValue(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (IsSensitiveKey(key))
        {
            return RedactedValue;
        }

        return value is string text ? Redact(text) : value;
    }

    /// <summary>Redacts known secret shapes in free-form text.</summary>
    public static string? Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var redacted = BearerTokenPattern().Replace(value, RedactedValue);
        redacted = JwtPattern().Replace(redacted, RedactedValue);
        redacted = GitHubTokenPattern().Replace(redacted, RedactedValue);
        redacted = AwsAccessKeyPattern().Replace(redacted, RedactedValue);
        redacted = CookieHeaderPattern().Replace(redacted, "$1" + RedactedValue);
        redacted = AuthorizationHeaderPattern().Replace(redacted, "$1$2" + RedactedValue);
        redacted = SecretAssignmentPattern().Replace(redacted, "$1=" + RedactedValue);
        redacted = TargetAssignmentPattern().Replace(redacted, "$1=" + RedactedValue);
        redacted = ConnectionStringPasswordPattern().Replace(redacted, "password=" + RedactedValue);
        redacted = EmailPattern().Replace(redacted, RedactedValue);
        redacted = SsnPattern().Replace(redacted, RedactedValue);
        redacted = PaymentCardPattern().Replace(redacted, RedactedValue);

        return redacted;
    }

    /// <summary>
    /// Redacts a request/response body: JSON is walked by key (so quoted keys, nesting and
    /// any content type are covered), anything else goes through <see cref="Redact"/>.
    /// </summary>
    public static string? RedactBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return body;
        }

        var trimmed = body.AsSpan().TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return Redact(body);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteRedacted(document.RootElement, writer, propertyName: null);
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return Redact(body);
        }
    }

    private static void WriteRedacted(JsonElement element, Utf8JsonWriter writer, string? propertyName)
    {
        if (propertyName is not null && IsSensitiveKey(propertyName))
        {
            writer.WriteStringValue(RedactedValue);
            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteRedacted(property.Value, writer, property.Name);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteRedacted(item, writer, propertyName: null);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(Redact(element.GetString()));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool IsSensitiveKey(string key)
        => SensitiveKeyFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase))
           || TargetDerivedKeyFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, 250)]
    private static partial Regex BearerTokenPattern();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+", RegexOptions.NonBacktracking, 250)]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"\bgh[pousr]_[A-Za-z0-9]{36,}", RegexOptions.NonBacktracking, 250)]
    private static partial Regex GitHubTokenPattern();

    [GeneratedRegex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.NonBacktracking, 250)]
    private static partial Regex AwsAccessKeyPattern();

    [GeneratedRegex(
        @"\b(password|passwd|pwd|secret|token|access[_-]?token|refresh[_-]?token|id[_-]?token|api[_-]?key|authorization|cookie|set[_-]?cookie|client[_-]?secret|private[_-]?key)\b[""']?\s*[:=]\s*(""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'|[^\s,;&]+)",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking,
        250)]
    private static partial Regex SecretAssignmentPattern();

    [GeneratedRegex(
        @"(?im)^(\s*(?:cookie|set-cookie)\s*:\s*)[^\r\n]+",
        RegexOptions.NonBacktracking,
        250)]
    private static partial Regex CookieHeaderPattern();

    [GeneratedRegex(
        @"(?im)^(\s*authorization\s*:\s*)([a-z]+\s+)?[^\r\n]+",
        RegexOptions.NonBacktracking,
        250)]
    private static partial Regex AuthorizationHeaderPattern();

    [GeneratedRegex(
        @"\b(target|target_url|target_host|request_body|response_body|http_body|tool_output|tool_result|raw_output|evidence|payload)\b\s*[:=]\s*(""[^""]*""|'[^']*'|[^\s,;]+)",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking,
        250)]
    private static partial Regex TargetAssignmentPattern();

    [GeneratedRegex(@"\b(?:password|pwd)\s*=\s*[^;\s]+", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, 250)]
    private static partial Regex ConnectionStringPasswordPattern();

    [GeneratedRegex(
        @"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        250)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, 250)]
    private static partial Regex SsnPattern();

    [GeneratedRegex(
        @"\b(?:4\d{12}(?:\d{3})?|5[1-5]\d{14}|3[47]\d{13})\b",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        250)]
    private static partial Regex PaymentCardPattern();
}