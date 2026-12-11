namespace Trex.Application.Scope;

/// <summary>
/// Bounds for scope decisions. Decisions expire quickly so a DNS answer cannot be reused
/// indefinitely; the egress boundary must re-evaluate an expired decision.
/// </summary>
public sealed record ScopeEvaluationOptions
{
    public TimeSpan DecisionTtl { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxResolvedAddresses { get; init; } = 16;

    public ScopeEvaluationOptions Validate()
    {
        if (DecisionTtl <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("Scope decision TTL must be positive.");
        }

        if (MaxResolvedAddresses is < 1 or > 256)
        {
            throw new InvalidOperationException("MaxResolvedAddresses must be between 1 and 256.");
        }

        return this;
    }
}