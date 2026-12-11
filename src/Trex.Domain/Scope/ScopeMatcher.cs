using System.Net;

namespace Trex.Domain.Scope;

/// <summary>
/// Deterministic rule matching. Denylist precedence is the caller's responsibility; this
/// matcher only answers whether an individual rule matches a normalized target and the
/// address set resolved at decision time.
/// </summary>
public static class ScopeMatcher
{
    public static ScopeRule? Match(
        IEnumerable<ScopeRule> rules,
        ScopeTarget target,
        IReadOnlyList<IPAddress> resolvedAddresses)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(resolvedAddresses);

        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (rule.Ports is not null && !rule.Ports.Value.Contains(target.Port))
            {
                continue;
            }

            if (Matches(rule, target, resolvedAddresses))
            {
                return rule;
            }
        }

        return null;
    }

    private static bool Matches(
        ScopeRule rule,
        ScopeTarget target,
        IReadOnlyList<IPAddress> resolvedAddresses) =>
        rule.TargetType switch
        {
            ScopeTargetType.Domain => target.TargetType == ScopeTargetType.Domain
                && string.Equals(target.Host, rule.Pattern, StringComparison.Ordinal),
            ScopeTargetType.WildcardDomain => MatchesWildcard(target, rule.Pattern),
            ScopeTargetType.IpAddress => MatchesAddress(rule.Pattern, target, resolvedAddresses),
            ScopeTargetType.Cidr => MatchesCidr(rule.Pattern, resolvedAddresses),
            _ => false
        };

    private static bool MatchesWildcard(ScopeTarget target, string pattern)
    {
        if (target.TargetType != ScopeTargetType.Domain)
        {
            return false;
        }

        // "*.example.com" matches a.example.com and b.a.example.com, but never the bare
        // example.com or a lookalike such as evilexample.com.
        var suffix = pattern[1..];
        return target.Host.Length > suffix.Length
            && target.Host.EndsWith(suffix, StringComparison.Ordinal);
    }

    private static bool MatchesAddress(
        string pattern,
        ScopeTarget target,
        IReadOnlyList<IPAddress> resolvedAddresses)
    {
        if (!IPAddress.TryParse(pattern, out var ruleAddress))
        {
            return false;
        }

        if (target.IsIpLiteral
            && IPAddress.TryParse(target.Host, out var targetAddress)
            && Normalize(targetAddress).Equals(Normalize(ruleAddress)))
        {
            return true;
        }

        return resolvedAddresses.Any(address => Normalize(address).Equals(Normalize(ruleAddress)));
    }

    private static bool MatchesCidr(string pattern, IReadOnlyList<IPAddress> resolvedAddresses)
    {
        if (!IPNetwork.TryParse(pattern, out var network))
        {
            return false;
        }

        return resolvedAddresses
            .Select(Normalize)
            .Any(address => address.AddressFamily == network.BaseAddress.AddressFamily
                && network.Contains(address));
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}