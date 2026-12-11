namespace Trex.Domain.Scope;

/// <summary>Allowlist or denylist membership. Denylist always takes precedence.</summary>
public enum ScopeListKind
{
    Allow,
    Deny
}