using System.Net;

namespace Trex.Domain.Scope;

/// <summary>
/// A single allow/deny rule for a domain, wildcard domain, IP address, or CIDR range, with an
/// optional port range. Parsing is deterministic and rejects ambiguous representations.
/// </summary>
public sealed record ScopeRule
{
    private ScopeRule(ScopeListKind listKind, ScopeTargetType targetType, string pattern, PortRange? ports)
    {
        ListKind = listKind;
        TargetType = targetType;
        Pattern = pattern;
        Ports = ports;
    }

    public ScopeListKind ListKind { get; }

    public ScopeTargetType TargetType { get; }

    public string Pattern { get; }

    public PortRange? Ports { get; }

    public static ScopeRule Create(ScopeListKind listKind, string pattern, PortRange? ports = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern, nameof(pattern));

        var trimmed = pattern.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal)
            || trimmed.Contains('?', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || trimmed.Contains('@', StringComparison.Ordinal)
            || trimmed.Contains('%', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Scope rules accept host/CIDR patterns only, not URLs, credentials, or zone ids.",
                nameof(pattern));
        }

        var (targetType, normalized) = Parse(trimmed);
        return new ScopeRule(listKind, targetType, normalized, ports);
    }

    /// <summary>Persistence rehydration. Does not re-parse; stored data is assumed validated.</summary>
    public static ScopeRule Rehydrate(
        ScopeListKind listKind,
        ScopeTargetType targetType,
        string pattern,
        PortRange? ports) =>
        new(listKind, targetType, pattern, ports);

    public ScopeRule WithListKind(ScopeListKind listKind) =>
        new(listKind, TargetType, Pattern, Ports);

    private static (ScopeTargetType Type, string Pattern) Parse(string value)
    {
        if (value.StartsWith("*.", StringComparison.Ordinal))
        {
            var suffix = value[2..];
            ValidateDomain(suffix);
            return (ScopeTargetType.WildcardDomain, $"*.{suffix.ToLowerInvariant()}");
        }

        if (value.Contains('/', StringComparison.Ordinal))
        {
            if (!IPNetwork.TryParse(value, out var network))
            {
                throw new ArgumentException($"'{value}' is not a valid CIDR range.", nameof(value));
            }

            return (ScopeTargetType.Cidr, network.ToString());
        }

        if (IPAddress.TryParse(value, out var address))
        {
            return (ScopeTargetType.IpAddress, address.ToString());
        }

        ValidateDomain(value);
        return (ScopeTargetType.Domain, value.TrimEnd('.').ToLowerInvariant());
    }

    private static void ValidateDomain(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Domain pattern cannot be empty.", nameof(value));
        }

        var domain = value.TrimEnd('.');
        if (domain.Length is 0 or > 253)
        {
            throw new ArgumentException("Domain pattern length is invalid.", nameof(value));
        }

        foreach (var rune in domain.EnumerateRunes())
        {
            if (rune.Value > 127)
            {
                throw new ArgumentException(
                    "Domain patterns must use ASCII (punycode) form.",
                    nameof(value));
            }
        }

        var labels = domain.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
            {
                throw new ArgumentException(
                    $"Domain label '{label}' has an invalid length.",
                    nameof(value));
            }

            if (label[0] == '-' || label[^1] == '-')
            {
                throw new ArgumentException(
                    $"Domain label '{label}' cannot start or end with a hyphen.",
                    nameof(value));
            }

            foreach (var character in label)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '-')
                {
                    throw new ArgumentException(
                        $"Domain label '{label}' contains an unsupported character.",
                        nameof(value));
                }
            }
        }
    }
}