using Microsoft.EntityFrameworkCore;

using Trex.Application.Engagements;
using Trex.Domain.Engagements;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Engagements;

/// <summary>Tenant-scoped EF Core repository for engagements.</summary>
public sealed class EfEngagementRepository(TrexDbContext dbContext) : IEngagementRepository
{
    public async Task<Engagement?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.Engagements
            .AsNoTracking()
            .FirstOrDefaultAsync(
                engagement => engagement.TenantId == tenantId && engagement.Id == engagementId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<Engagement>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId)
            .OrderByDescending(engagement => engagement.UpdatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engagement);

        dbContext.Engagements.Add(EngagementRecord.FromDomain(engagement));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        Engagement engagement,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(engagement);

        var record = await dbContext.Engagements
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == engagement.TenantId && candidate.Id == engagement.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(engagement.TenantId, engagement.Id);

        if (record.Version != expectedVersion)
        {
            throw new EngagementConcurrencyException(engagement.Id);
        }

        record.Name = engagement.Name;
        record.State = engagement.State;
        record.UpdatedAtUtc = engagement.UpdatedAtUtc;
        record.Version = engagement.Version;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new EngagementConcurrencyException(engagement.Id, exception);
        }
    }
}