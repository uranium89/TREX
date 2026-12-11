using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Governance;

/// <summary>Validated-by-domain content for a new Rules of Engagement draft.</summary>
public sealed record RoeContent
{
    public required string AuthorizingParty { get; init; }

    public required string DocumentHash { get; init; }

    public required string SignatureMetadata { get; init; }

    public required DateTimeOffset ValidFromUtc { get; init; }

    public required DateTimeOffset ValidUntilUtc { get; init; }

    public required string TimeZoneId { get; init; }

    public required IReadOnlyList<ScopeRule> AllowRules { get; init; }

    public required IReadOnlyList<ScopeRule> DenyRules { get; init; }

    public required IReadOnlyList<ActionClass> PermittedActionClasses { get; init; }

    public required IReadOnlyList<RateLimit> RateLimits { get; init; }
}