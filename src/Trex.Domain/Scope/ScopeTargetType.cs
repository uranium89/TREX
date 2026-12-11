namespace Trex.Domain.Scope;

/// <summary>Supported target representations. Anything else is denied at parse time.</summary>
public enum ScopeTargetType
{
    Domain,
    WildcardDomain,
    IpAddress,
    Cidr
}