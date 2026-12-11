using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>Durable EF Core store for stop state.</summary>
public sealed class EfStopStateRepository(TrexDbContext dbContext) : IStopStateRepository
{
    public async Task<StopState?> FindAsync(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.StopStates
            .AsNoTracking()
            .FirstOrDefaultAsync(
                state => state.TenantId == tenantId
                    && state.Scope == scope
                    && state.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task AddAsync(StopState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        dbContext.StopStates.Add(StopStateRecord.FromDomain(state));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        StopState state,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        var record = await dbContext.StopStates
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == state.TenantId
                    && candidate.Scope == state.Scope
                    && candidate.EngagementId == state.EngagementId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The stop state does not exist.");

        if (record.Revision != expectedRevision)
        {
            throw new InvalidOperationException(
                "The stop state was modified concurrently; reload and retry the stop.");
        }

        record.IsStopped = state.IsStopped;
        record.Reason = state.Reason;
        record.StoppedBy = state.StoppedBy;
        record.StoppedByCategory = state.StoppedByCategory;
        record.StoppedAtUtc = state.StoppedAtUtc;
        record.ClearedBy = state.ClearedBy;
        record.ClearedAtUtc = state.ClearedAtUtc;
        record.Revision = state.Revision;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new InvalidOperationException(
                "The stop state was modified concurrently; reload and retry the stop.",
                exception);
        }
    }
}