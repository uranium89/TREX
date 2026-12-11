using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Evidence;
using Trex.Infrastructure.Observability;

namespace Trex.Infrastructure.Evidence;

/// <summary>
/// Redacts known secret shapes and sensitive JSON keys before evidence is hashed and
/// encrypted. JSON structure is preserved so reviewers can still interpret redaction.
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
        "session_id"
    };

    public RedactionResult Redact(string content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(contentType);

        var original = content;
        var changed = false;
        var redacted = content;

        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            redacted = RedactJson(content, ref changed);
        }

        redacted = SensitiveDataRedactor.Redact(redacted) ?? string.Empty;
        changed |= !string.Equals(redacted, original, StringComparison.Ordinal);

        return new RedactionResult(
            redacted,
            changed,
            changed
                ? $"Sensitive values were redacted from the {contentType} body."
                : null);
    }

    private static string RedactJson(string content, ref bool changed)
    {
        try
        {
            var node = JsonNode.Parse(content);
            if (node is null)
            {
                return content;
            }

            RedactNode(node, ref changed);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }
        catch (JsonException)
        {
            return content;
        }
    }

    private static void RedactNode(JsonNode node, ref bool changed)
    {
        switch (node)
        {
            case JsonObject item:
                foreach (var key in item.Select(pair => pair.Key).ToArray())
                {
                    if (IsSensitive(key))
                    {
                        item[key] = "[REDACTED]";
                        changed = true;
                    }
                    else if (item[key] is { } child)
                    {
                        RedactNode(child, ref changed);
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null)
                    {
                        RedactNode(child, ref changed);
                    }
                }

                break;
        }
    }

    private static bool IsSensitive(string key) =>
        SensitiveKeys.Contains(key)
        || key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || key.Contains("credential", StringComparison.OrdinalIgnoreCase)
        || key.Contains("authorization", StringComparison.OrdinalIgnoreCase)
        || key.Contains("cookie", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_token", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_key", StringComparison.OrdinalIgnoreCase);
}