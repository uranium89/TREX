using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Evidence;
using Trex.Infrastructure.Observability;

namespace Trex.Infrastructure.Evidence;

/// <summary>
/// Redaction policy for evidence. Exact allowlisted values are preserved to handle known
/// false positives; everything else matching credential or personal-data rules is redacted
/// irreversibly before hashing and encryption.
/// </summary>
public sealed record EvidenceRedactionOptions
{
    public IReadOnlyList<string> AllowlistedValues { get; init; } = [];
}

/// <summary>
/// Redacts known secret shapes, personal data, and sensitive JSON keys before evidence is
/// hashed and encrypted. JSON structure is preserved so reviewers can still interpret what
/// was removed.
/// </summary>
public sealed class RedactingEvidenceRedactor : IEvidenceRedactor
{
    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "access_token",
        "refresh_token",
        "api_key",
        "apikey",
        "authorization",
        "cookie",
        "set-cookie",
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
    };

    private readonly string[] _allowlistedValues;

    public RedactingEvidenceRedactor(EvidenceRedactionOptions? options = null)
    {
        _allowlistedValues = (options?.AllowlistedValues ?? [])
            .Where(value => !string.IsNullOrEmpty(value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public RedactionResult Redact(string content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(contentType);

        var original = content;
        var placeholders = new List<(string Token, string Value)>();
        var prepared = content;
        for (var index = 0; index < _allowlistedValues.Length; index++)
        {
            var value = _allowlistedValues[index];
            var token = $"TREXALLOWVALUE{index}";
            if (prepared.Contains(value, StringComparison.Ordinal))
            {
                prepared = prepared.Replace(value, token, StringComparison.Ordinal);
                placeholders.Add((token, value));
            }
        }

        var changed = false;
        var redacted = prepared;
        var tokens = placeholders.Select(placeholder => placeholder.Token).ToHashSet(StringComparer.Ordinal);
        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            redacted = RedactJson(prepared, tokens, ref changed);
        }

        redacted = SensitiveDataRedactor.Redact(redacted) ?? string.Empty;
        foreach (var (token, value) in placeholders)
        {
            redacted = redacted.Replace(token, value, StringComparison.Ordinal);
        }

        changed |= !string.Equals(redacted, original, StringComparison.Ordinal);

        return new RedactionResult(
            redacted,
            changed,
            changed
                ? $"Credentials or personal data were redacted from the {contentType} body."
                : null);
    }

    private static string RedactJson(string content, IReadOnlySet<string> allowlistTokens, ref bool changed)
    {
        try
        {
            var node = JsonNode.Parse(content);
            if (node is null)
            {
                return content;
            }

            RedactNode(node, allowlistTokens, ref changed);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }
        catch (JsonException)
        {
            return content;
        }
    }

    private static void RedactNode(
        JsonNode node,
        IReadOnlySet<string> allowlistTokens,
        ref bool changed)
    {
        switch (node)
        {
            case JsonObject item:
                foreach (var key in item.Select(pair => pair.Key).ToArray())
                {
                    if (IsSensitive(key) && !IsAllowlisted(item[key], allowlistTokens))
                    {
                        item[key] = "[REDACTED]";
                        changed = true;
                    }
                    else if (item[key] is { } child)
                    {
                        RedactNode(child, allowlistTokens, ref changed);
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null)
                    {
                        RedactNode(child, allowlistTokens, ref changed);
                    }
                }

                break;
        }
    }

    private static bool IsAllowlisted(JsonNode? node, IReadOnlySet<string> allowlistTokens)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return false;
        }

        return allowlistTokens.Any(token => text.Contains(token, StringComparison.Ordinal));
    }

    private static bool IsSensitive(string key) =>
        SensitiveKeys.Contains(key)
        || key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || key.Contains("credential", StringComparison.OrdinalIgnoreCase)
        || key.Contains("authorization", StringComparison.OrdinalIgnoreCase)
        || key.Contains("cookie", StringComparison.OrdinalIgnoreCase)
        || key.Contains("email", StringComparison.OrdinalIgnoreCase)
        || key.Contains("ssn", StringComparison.OrdinalIgnoreCase)
        || key.Contains("social", StringComparison.OrdinalIgnoreCase)
        || key.Contains("card", StringComparison.OrdinalIgnoreCase)
        || key.Contains("date_of_birth", StringComparison.OrdinalIgnoreCase)
        || key.Contains("phone", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_token", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_key", StringComparison.OrdinalIgnoreCase);
}