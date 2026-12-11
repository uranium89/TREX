namespace Trex.Domain.Scope;

/// <summary>
/// A normalized target host and port. Parsing rejects URLs, wildcards, CIDR blocks, and
/// other ambiguous representations; callers must provide one concrete target.
/// </summary>
public sealed record ScopeTarget
{
    private ScopeTarget(string host, int port, ScopeTargetType targetType)
    {
        Host = host;
        Port = port;
        TargetType = targetType;
    }

    public string Host { get; }

    public int Port { get; }

    public ScopeTargetType TargetType { get; }

    public bool IsIpLiteral => TargetType == ScopeTargetType.IpAddress;

    public static ScopeTarget Create(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host, nameof(host));
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        var parsed = ScopeRule.Create(ScopeListKind.Allow, host.Trim());
        if (parsed.TargetType is ScopeTargetType.WildcardDomain or ScopeTargetType.Cidr)
        {
            throw new ArgumentException(
                "A target must be one concrete host or IP address, not a wildcard or range.",
                nameof(host));
        }

        return new ScopeTarget(parsed.Pattern, port, parsed.TargetType);
    }

    public override string ToString() =>
        Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]:{Port}" : $"{Host}:{Port}";
}