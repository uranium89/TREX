namespace Trex.Domain.Scope;

/// <summary>
/// Result of a scope evaluation. The resolved address set is the set the egress boundary must
/// enforce for this decision; a later DNS change requires a new decision.
/// </summary>
public sealed record ScopeDecision
{
    private ScopeDecision(
        ScopeTarget? target,
        string requestedHost,
        int requestedPort,
        bool isAllowed,
        string reason,
        ScopeRule? matchedRule,
        IReadOnlyList<string> resolvedAddresses,
        string? roeReference,
        DateTimeOffset evaluatedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        Target = target;
        RequestedHost = requestedHost;
        RequestedPort = requestedPort;
        IsAllowed = isAllowed;
        Reason = reason;
        MatchedRule = matchedRule;
        ResolvedAddresses = resolvedAddresses;
        RoeReference = roeReference;
        EvaluatedAtUtc = evaluatedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public ScopeTarget? Target { get; }

    public string RequestedHost { get; }

    public int RequestedPort { get; }

    public bool IsAllowed { get; }

    public string Reason { get; }

    public ScopeRule? MatchedRule { get; }

    public IReadOnlyList<string> ResolvedAddresses { get; }

    public string? RoeReference { get; }

    public DateTimeOffset EvaluatedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public bool IsExpiredAt(DateTimeOffset instant) => instant.ToUniversalTime() > ExpiresAtUtc;

    public static ScopeDecision Allow(
        ScopeTarget target,
        string reason,
        ScopeRule matchedRule,
        IReadOnlyList<string> resolvedAddresses,
        string roeReference,
        DateTimeOffset evaluatedAtUtc,
        DateTimeOffset expiresAtUtc) =>
        new(
            target,
            target.Host,
            target.Port,
            true,
            reason,
            matchedRule,
            resolvedAddresses,
            roeReference,
            evaluatedAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime());

    public static ScopeDecision Deny(
        string requestedHost,
        int requestedPort,
        string reason,
        ScopeTarget? target,
        ScopeRule? matchedRule,
        IReadOnlyList<string> resolvedAddresses,
        string? roeReference,
        DateTimeOffset evaluatedAtUtc,
        DateTimeOffset expiresAtUtc) =>
        new(
            target,
            requestedHost,
            requestedPort,
            false,
            reason,
            matchedRule,
            resolvedAddresses,
            roeReference,
            evaluatedAtUtc.ToUniversalTime(),
            expiresAtUtc.ToUniversalTime());
}