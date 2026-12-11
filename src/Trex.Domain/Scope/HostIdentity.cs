using System.Net;

namespace Trex.Domain.Scope;

/// <summary>
/// Canonical per-host identity used by rate, burst, and concurrency controls. Normalization
/// is deterministic so lookalike spellings cannot create extra buckets.
/// </summary>
public static class HostIdentity
{
    public static string Normalize(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host, nameof(host));

        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Length == 0
            || trimmed.Contains("://", StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('@', StringComparison.Ordinal)
            || trimmed.Contains('?', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(
                "A host identity must be one concrete host or IP literal.",
                nameof(host));
        }

        if (IPAddress.TryParse(trimmed, out var address))
        {
            var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            return normalized.ToString().ToLowerInvariant();
        }

        if (trimmed.EndsWith('.'))
        {
            trimmed = trimmed[..^1];
        }

        if (trimmed.Length is 0 or > 253)
        {
            throw new ArgumentException("The host name length is invalid.", nameof(host));
        }

        foreach (var label in trimmed.Split('.'))
        {
            if (label.Length is 0 or > 63
                || label[0] == '-'
                || label[^1] == '-'
                || label.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character != '-'))
            {
                throw new ArgumentException(
                    "The host name contains an invalid label.",
                    nameof(host));
            }
        }

        return trimmed.ToLowerInvariant();
    }
}