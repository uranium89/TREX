using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>Tenant-scoped EF Core repository for per-engagement action policies.</summary>
public sealed class EfActionPolicyRepository(TrexDbContext dbContext) : IActionPolicyRepository
{
    public async Task<ActionPolicy?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ActionPolicies
            .AsNoTracking()
            .FirstOrDefaultAsync(
                policy => policy.TenantId == tenantId && policy.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);

        dbContext.ActionPolicies.Add(ActionPolicyRecord.FromDomain(policy));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        ActionPolicy policy,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var record = await dbContext.ActionPolicies
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == policy.TenantId
                    && candidate.EngagementId == policy.EngagementId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException(
                $"Action policy for engagement '{policy.EngagementId}' was not found.");

        if (record.Revision != expectedRevision)
        {
            throw new ActionPolicyConcurrencyException(
                policy.EngagementId,
                new InvalidOperationException("Stored revision does not match the expected revision."));
        }

        record.Version = policy.Version;
        record.Revision = policy.Revision;
        record.ModesJson = ActionPolicySerialization.SerializeModes(policy.Modes);
        record.UpdatedAtUtc = policy.UpdatedAtUtc;
        record.UpdatedBy = policy.UpdatedBy;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ActionPolicyConcurrencyException(policy.EngagementId, exception);
        }
    }
}