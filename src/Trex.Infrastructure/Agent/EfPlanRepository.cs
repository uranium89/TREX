using Microsoft.EntityFrameworkCore;

using Trex.Application.Agent;
using Trex.Domain.Agent;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Agent;

public sealed class EfPlanRepository(TrexDbContext dbContext) : IPlanRepository
{
    public async Task<Plan?> FindByKeyAsync(
        string tenantId,
        Guid engagementId,
        string planKey,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Plans
            .AsNoTracking()
            .FirstOrDefaultAsync(
                plan => plan.TenantId == tenantId
                    && plan.EngagementId == engagementId
                    && plan.PlanKey == planKey,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<Plan> SaveAsync(
        Plan plan,
        IReadOnlyList<Intent> intents,
        CancellationToken cancellationToken = default)
    {
        var existing = await FindByKeyAsync(plan.TenantId, plan.EngagementId, plan.PlanKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        dbContext.Plans.Add(PlanRecord.FromDomain(plan));
        dbContext.Intents.AddRange(intents.Select(IntentRecord.FromDomain));

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return plan;
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            dbContext.ChangeTracker.Clear();
            var existingPlan = await FindByKeyAsync(
                plan.TenantId, plan.EngagementId, plan.PlanKey, cancellationToken).ConfigureAwait(false);
            if (existingPlan is null)
            {
                throw;
            }

            return existingPlan;
        }
    }

    public async Task<IReadOnlyList<Intent>> ListIntentsAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.Intents
            .AsNoTracking()
            .Where(intent => intent.TenantId == tenantId && intent.EngagementId == engagementId)
            .OrderBy(intent => intent.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<Intent?> FindIntentAsync(
        string tenantId,
        Guid engagementId,
        Guid intentId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Intents
            .AsNoTracking()
            .FirstOrDefaultAsync(
                intent => intent.TenantId == tenantId
                    && intent.EngagementId == engagementId
                    && intent.Id == intentId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task SaveIntentAsync(
        Intent intent,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Intents
            .FirstAsync(
                item => item.TenantId == intent.TenantId
                    && item.EngagementId == intent.EngagementId
                    && item.Id == intent.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (record.Revision != expectedRevision)
        {
            throw new InvalidOperationException("Intent was modified concurrently; reload before retrying.");
        }

        record.Status = intent.Status;
        record.Attempts = intent.Attempts;
        record.ClaimedBy = intent.ClaimedBy;
        record.ClaimedAtUtc = intent.ClaimedAtUtc;
        record.UpdatedAtUtc = intent.UpdatedAtUtc;
        record.Revision = intent.Revision;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}