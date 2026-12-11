using Trex.Application.Governance;
using Trex.Domain.Governance;

namespace Trex.AgentRuntime.Tests.Support;

internal sealed class TestRateLimitStore(bool allowed = true) : IRateLimitStore
{
    public Task<RateLimitDecision> CheckAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(allowed
            ? RateLimitDecision.Allow()
            : RateLimitDecision.Deny("test", now.AddMinutes(1)));

    public Task<RateLimitDecision> TryConsumeAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(allowed
            ? RateLimitDecision.Allow()
            : RateLimitDecision.Deny("test", now.AddMinutes(1)));
}