using Trex.Domain.Governance;

namespace Trex.Application.Governance;

public sealed record RateLimitDecision(
    bool Allowed,
    string Reason,
    string? LimitName,
    long Remaining,
    DateTimeOffset? ResetsAtUtc)
{
    public static RateLimitDecision Allow(long remaining = long.MaxValue) =>
        new(true, "Rate limit allows the action.", null, remaining, null);

    public static RateLimitDecision Deny(string limitName, DateTimeOffset resetsAtUtc) =>
        new(false, $"Rate limit '{limitName}' is exhausted.", limitName, 0, resetsAtUtc);
}

/// <summary>
/// Durable per-engagement action counters. Limits are keyed by their RoE name and a bucket
/// (for example "tool"), so restart and concurrent workers share the same budget.
/// </summary>
public interface IRateLimitStore
{
    Task<RateLimitDecision> CheckAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<RateLimitDecision> TryConsumeAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}

public sealed class RateLimitService
{
    private readonly IRateLimitStore _store;

    public RateLimitService(IRateLimitStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task<RateLimitDecision> CheckAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        _store.CheckAsync(tenantId, engagementId, limits, bucket, cost, now, cancellationToken);

    public Task<RateLimitDecision> TryConsumeAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        _store.TryConsumeAsync(tenantId, engagementId, limits, bucket, cost, now, cancellationToken);
}