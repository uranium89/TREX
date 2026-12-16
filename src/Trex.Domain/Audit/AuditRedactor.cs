using System.Text.RegularExpressions;

namespace Trex.Domain.Audit;

/// <summary>
/// Removes common credential forms before text is written to the audit trail. This is a
/// defense-in-depth filter, not permission to place secrets in audit fields.
/// </summary>
public static partial class AuditRedactor
{
    public const string Redacted = "[REDACTED]";

    public static string? Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var redacted = BearerTokenRegex().Replace(value, $"Bearer {Redacted}");
        redacted = CookieHeaderRegex().Replace(redacted, $"$1{Redacted}");
        redacted = KeyValueSecretRegex().Replace(
            redacted,
            match => $"{match.Groups["key"].Value}={Redacted}");
        redacted = CommonSecretRegex().Replace(redacted, Redacted);
        return redacted;
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/=-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(
        @"(?im)^(\s*(?:cookie|set-cookie)\s*:\s*).+$",
        RegexOptions.CultureInvariant)]
    private static partial Regex CookieHeaderRegex();

    [GeneratedRegex(
        @"(?<key>password|passwd|pwd|secret|token|access[_-]?token|refresh[_-]?token|id[_-]?token|api[_-]?key|authorization|cookie|session[_-]?id)[""']?\s*[:=]\s*(?:Bearer\s+|Basic\s+)?[^;\s,]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(
        @"(AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY-----)",
        RegexOptions.CultureInvariant)]
    private static partial Regex CommonSecretRegex();
}