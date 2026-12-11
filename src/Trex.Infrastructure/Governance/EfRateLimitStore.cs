using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>
/// PostgreSQL rate-limit counters. TryConsume is transactional and conditional, so concurrent
/// workers cannot exceed a window. Check is non-mutating for planner guardrails.
/// </summary>
public sealed class EfRateLimitStore(TrexDbContext dbContext) : IRateLimitStore
{
    public async Task<RateLimitDecision> CheckAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var instant = now.ToUniversalTime();
        long remaining = long.MaxValue;

        foreach (var limit in limits)
        {
            var cutoff = instant.Subtract(limit.Window);
            var row = await dbContext.RateLimitCounters
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.TenantId == tenantId
                        && item.EngagementId == engagementId
                        && item.Bucket == bucket
                        && item.Name == limit.Name,
                    cancellationToken)
                .ConfigureAwait(false);

            if (row is null || row.WindowStartUtc <= cutoff)
            {
                remaining = Math.Min(remaining, limit.MaxActions - cost);
                continue;
            }

            var available = limit.MaxActions - row.Count;
            if (available < cost)
            {
                return RateLimitDecision.Deny(limit.Name, row.WindowStartUtc.Add(limit.Window));
            }

            remaining = Math.Min(remaining, available - cost);
        }

        return RateLimitDecision.Allow(remaining);
    }

    public async Task<RateLimitDecision> TryConsumeAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyList<RateLimit> limits,
        string bucket,
        int cost,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (limits.Count == 0)
        {
            return RateLimitDecision.Allow();
        }

        var instant = now.ToUniversalTime();
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        long remaining = long.MaxValue;
        foreach (var limit in limits)
        {
            var cutoff = instant.Subtract(limit.Window);

            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO rate_limit_counters
                    (tenant_id, engagement_id, bucket, name, window_start_utc, count)
                VALUES
                    ({tenantId}, {engagementId}, {bucket}, {limit.Name}, {instant}, 0)
                ON CONFLICT (tenant_id, engagement_id, bucket, name) DO NOTHING
                """,
                cancellationToken).ConfigureAwait(false);

            var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE rate_limit_counters
                SET window_start_utc = CASE
                        WHEN window_start_utc <= {cutoff} THEN {instant}
                        ELSE window_start_utc
                    END,
                    count = CASE
                        WHEN window_start_utc <= {cutoff} THEN {cost}
                        ELSE count + {cost}
                    END
                WHERE tenant_id = {tenantId}
                  AND engagement_id = {engagementId}
                  AND bucket = {bucket}
                  AND name = {limit.Name}
                  AND (window_start_utc <= {cutoff} OR count + {cost} <= {limit.MaxActions})
                """,
                cancellationToken).ConfigureAwait(false);

            if (updated == 0)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                var row = await dbContext.RateLimitCounters
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        item => item.TenantId == tenantId
                            && item.EngagementId == engagementId
                            && item.Bucket == bucket
                            && item.Name == limit.Name,
                        cancellationToken)
                    .ConfigureAwait(false);
                return RateLimitDecision.Deny(
                    limit.Name,
                    row?.WindowStartUtc.Add(limit.Window) ?? instant.Add(limit.Window));
            }

            remaining = Math.Min(remaining, limit.MaxActions - cost);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return RateLimitDecision.Allow(Math.Max(0, remaining));
    }
}