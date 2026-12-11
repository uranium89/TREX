using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>Tenant-scoped, versioned EF Core repository for Rules of Engagement.</summary>
public sealed class EfRoeRepository(TrexDbContext dbContext) : IRoeRepository
{
    public async Task<RulesOfEngagement?> FindAsync(
        string tenantId,
        Guid engagementId,
        int version,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RoeVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                roe => roe.TenantId == tenantId
                    && roe.EngagementId == engagementId
                    && roe.Version == version,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<RulesOfEngagement?> FindLatestAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RoeVersions
            .AsNoTracking()
            .Where(roe => roe.TenantId == tenantId && roe.EngagementId == engagementId)
            .OrderByDescending(roe => roe.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<RulesOfEngagement?> FindCurrentApprovedAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.RoeVersions
            .AsNoTracking()
            .Where(roe => roe.TenantId == tenantId
                && roe.EngagementId == engagementId
                && roe.Status == RoeStatus.Approved)
            .OrderByDescending(roe => roe.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.RoeVersions
            .AsNoTracking()
            .Where(roe => roe.TenantId == tenantId && roe.EngagementId == engagementId)
            .OrderByDescending(roe => roe.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roe);

        dbContext.RoeVersions.Add(RulesOfEngagementRecord.FromDomain(roe));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        RulesOfEngagement roe,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roe);

        var record = await dbContext.RoeVersions
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == roe.TenantId
                    && candidate.EngagementId == roe.EngagementId
                    && candidate.Version == roe.Version,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new RoeNotFoundException(roe.TenantId, roe.EngagementId, roe.Version);

        if (record.Revision != expectedRevision)
        {
            throw new RoeConcurrencyException(
                roe.EngagementId,
                roe.Version,
                new InvalidOperationException("Stored revision does not match the expected revision."));
        }

        record.Status = roe.Status;
        record.ApprovedBy = roe.ApprovedBy;
        record.ApprovedAtUtc = roe.ApprovedAtUtc;
        record.ApprovalCorrelationId = roe.ApprovalCorrelationId;
        record.Revision = roe.Revision;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new RoeConcurrencyException(roe.EngagementId, roe.Version, exception);
        }
    }
}