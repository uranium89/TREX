using System.Text.Json;

namespace Trex.Application.Governance;

/// <summary>
/// Strict argv-prefix matching for interception rules. Shell wrappers and metacharacters are
/// rejected so a rule can never be bypassed by chaining, pipes, substitutions, or `sh -c`.
/// </summary>
public static class ArgvPrefixMatcher
{
    private static readonly string[] Wrappers =
    [
        "sh", "bash", "zsh", "dash", "cmd", "powershell", "pwsh", "env", "xargs"
    ];

    private static readonly string[] Metacharacters =
    [
        "|", "&&", "||", ";", "$(", "`", ">", "<", "\n", "\r"
    ];

    public static bool TryValidate(string pattern, out IReadOnlyList<string> tokens, out string reason)
    {
        tokens = [];
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(pattern))
        {
            reason = "Pattern is required.";
            return false;
        }

        string[]? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<string[]>(pattern);
        }
        catch (JsonException)
        {
            reason = "Pattern must be a JSON array of tokens.";
            return false;
        }

        if (parsed is null || parsed.Length is < 1 or > 8)
        {
            reason = "Pattern must contain between 1 and 8 tokens.";
            return false;
        }

        foreach (var token in parsed)
        {
            if (string.IsNullOrWhiteSpace(token) || ContainsMetacharacter(token))
            {
                reason = "Pattern tokens must be non-empty and free of shell metacharacters.";
                return false;
            }
        }

        if (Wrappers.Contains(parsed[0], StringComparer.OrdinalIgnoreCase))
        {
            reason = "Wrapper binaries are not allowed in an argv-prefix rule.";
            return false;
        }

        tokens = parsed;
        return true;
    }

    public static bool Matches(string pattern, string command, out string reason)
    {
        if (!TryValidate(pattern, out var tokens, out reason))
        {
            return false;
        }

        if (ContainsMetacharacter(command))
        {
            reason = "Command contains shell metacharacters and cannot be auto-allowed.";
            return false;
        }

        var actual = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (actual.Length == 0)
        {
            reason = "Command is empty.";
            return false;
        }

        if (Wrappers.Contains(actual[0], StringComparer.OrdinalIgnoreCase))
        {
            reason = "Wrapper binaries are never auto-allowed.";
            return false;
        }

        if (actual.Length < tokens.Count)
        {
            reason = "Command is shorter than the pattern prefix.";
            return false;
        }

        for (var index = 0; index < tokens.Count; index++)
        {
            if (!string.Equals(actual[index], tokens[index], StringComparison.Ordinal))
            {
                reason = $"Token {index + 1} does not match the pattern prefix.";
                return false;
            }
        }

        reason = "Command matches the argv-prefix rule.";
        return true;
    }

    private static bool ContainsMetacharacter(string value) =>
        Metacharacters.Any(item => value.Contains(item, StringComparison.Ordinal));
}