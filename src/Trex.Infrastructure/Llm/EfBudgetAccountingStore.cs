using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Domain.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// Atomic PostgreSQL accounting. Engagement and worker rows are updated with conditional SQL
/// inside one transaction; row locks serialize concurrent workers so caps cannot be exceeded.
/// </summary>
public sealed class EfBudgetAccountingStore(TrexDbContext dbContext) : IBudgetAccountingStore
{
    public async Task<BudgetReservation?> TryReserveAsync(
        BudgetPolicy policy,
        string tenantId,
        Guid engagementId,
        string workerId,
        string intentId,
        long estimatedTokens,
        DateTimeOffset reservedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO llm_budget_usage
                (tenant_id, engagement_id, scope, worker_id, token_cap, turn_cap, tokens_used, turns_used)
            VALUES
                ({tenantId}, {engagementId}, 'Engagement', '', {policy.EngagementTokenCap}, {policy.EngagementTurnCap}, 0, 0)
            ON CONFLICT (tenant_id, engagement_id, scope, worker_id) DO UPDATE
                SET token_cap = EXCLUDED.token_cap, turn_cap = EXCLUDED.turn_cap
            """,
            cancellationToken).ConfigureAwait(false);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO llm_budget_usage
                (tenant_id, engagement_id, scope, worker_id, token_cap, turn_cap, tokens_used, turns_used)
            VALUES
                ({tenantId}, {engagementId}, 'Worker', {workerId}, {policy.WorkerTokenCap}, {policy.WorkerTurnCap}, 0, 0)
            ON CONFLICT (tenant_id, engagement_id, scope, worker_id) DO UPDATE
                SET token_cap = EXCLUDED.token_cap, turn_cap = EXCLUDED.turn_cap
            """,
            cancellationToken).ConfigureAwait(false);

        var engagementRows = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE llm_budget_usage
            SET tokens_used = tokens_used + {estimatedTokens},
                turns_used = turns_used + 1
            WHERE tenant_id = {tenantId}
              AND engagement_id = {engagementId}
              AND scope = 'Engagement'
              AND worker_id = ''
              AND tokens_used + {estimatedTokens} <= token_cap
              AND turns_used + 1 <= turn_cap
            """,
            cancellationToken).ConfigureAwait(false);

        if (engagementRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var workerRows = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE llm_budget_usage
            SET tokens_used = tokens_used + {estimatedTokens},
                turns_used = turns_used + 1
            WHERE tenant_id = {tenantId}
              AND engagement_id = {engagementId}
              AND scope = 'Worker'
              AND worker_id = {workerId}
              AND tokens_used + {estimatedTokens} <= token_cap
              AND turns_used + 1 <= turn_cap
            """,
            cancellationToken).ConfigureAwait(false);

        if (workerRows == 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var usageRows = await dbContext.BudgetUsages
            .AsNoTracking()
            .Where(usage => usage.TenantId == tenantId
                && usage.EngagementId == engagementId
                && (usage.Scope == BudgetScope.Engagement
                    || (usage.Scope == BudgetScope.Worker && usage.WorkerId == workerId)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var engagementUsage = usageRows.Single(usage => usage.Scope == BudgetScope.Engagement).ToDomain();
        var workerUsage = usageRows.Single(usage => usage.Scope == BudgetScope.Worker).ToDomain();
        var reservation = new BudgetReservation(
            Guid.NewGuid(),
            tenantId,
            engagementId,
            workerId,
            intentId,
            estimatedTokens,
            reservedAtUtc.ToUniversalTime(),
            engagementUsage,
            workerUsage);

        dbContext.BudgetReservations.Add(new BudgetReservationRecord
        {
            TenantId = tenantId,
            Id = reservation.Id,
            EngagementId = engagementId,
            WorkerId = workerId,
            IntentId = intentId,
            EstimatedTokens = estimatedTokens,
            Status = BudgetReservationStatus.Reserved,
            ReservedAtUtc = reservation.ReservedAtUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return reservation;
    }

    public async Task ReconcileAsync(
        string tenantId,
        Guid reservationId,
        long actualTokens,
        bool isEstimated,
        DateTimeOffset reconciledAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var reservation = await dbContext.BudgetReservations
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == reservationId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Budget reservation '{reservationId}' was not found.");

        if (reservation.Status == BudgetReservationStatus.Reconciled)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var delta = Math.Max(0, actualTokens) - reservation.EstimatedTokens;

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE llm_budget_usage
            SET tokens_used = GREATEST(0, tokens_used + {delta})
            WHERE tenant_id = {tenantId}
              AND engagement_id = {reservation.EngagementId}
            """,
            cancellationToken).ConfigureAwait(false);

        reservation.ActualTokens = Math.Max(0, actualTokens);
        reservation.IsEstimated = isEstimated;
        reservation.Status = BudgetReservationStatus.Reconciled;
        reservation.ReconciledAtUtc = reconciledAtUtc.ToUniversalTime();

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BudgetUsage>> GetUsageAsync(
        string tenantId,
        Guid engagementId,
        string? workerId = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.BudgetUsages
            .AsNoTracking()
            .Where(usage => usage.TenantId == tenantId && usage.EngagementId == engagementId);

        if (!string.IsNullOrWhiteSpace(workerId))
        {
            query = query.Where(usage => usage.Scope == BudgetScope.Engagement
                || (usage.Scope == BudgetScope.Worker && usage.WorkerId == workerId));
        }

        var rows = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(row => row.ToDomain()).ToArray();
    }
}