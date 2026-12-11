using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Domain.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

public sealed class EfBudgetPolicyRepository(TrexDbContext dbContext) : IBudgetPolicyRepository
{
    public async Task<BudgetPolicy?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.BudgetPolicies
            .AsNoTracking()
            .FirstOrDefaultAsync(
                policy => policy.TenantId == tenantId && policy.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task AddAsync(BudgetPolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);

        dbContext.BudgetPolicies.Add(BudgetPolicyRecord.FromDomain(policy));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        BudgetPolicy policy,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var record = await dbContext.BudgetPolicies
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == policy.TenantId
                    && candidate.EngagementId == policy.EngagementId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Budget policy for engagement '{policy.EngagementId}' was not found.");

        if (record.Revision != expectedRevision)
        {
            throw new BudgetConcurrencyException(
                policy.EngagementId,
                new InvalidOperationException("Stored revision does not match the expected revision."));
        }

        record.EngagementTokenCap = policy.EngagementTokenCap;
        record.EngagementTurnCap = policy.EngagementTurnCap;
        record.WorkerTokenCap = policy.WorkerTokenCap;
        record.WorkerTurnCap = policy.WorkerTurnCap;
        record.WrapUpThresholdPercent = policy.WrapUpThresholdPercent;
        record.Revision = policy.Revision;
        record.UpdatedAtUtc = policy.UpdatedAtUtc;
        record.UpdatedBy = policy.UpdatedBy;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new BudgetConcurrencyException(policy.EngagementId, exception);
        }
    }
}