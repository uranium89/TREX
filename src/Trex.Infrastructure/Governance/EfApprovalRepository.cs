using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>Tenant-scoped EF Core repository for individual action approvals.</summary>
public sealed class EfApprovalRepository(TrexDbContext dbContext) : IApprovalRepository
{
    public async Task<ApprovalRequest?> FindAsync(
        string tenantId,
        Guid approvalId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ApprovalRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(
                approval => approval.TenantId == tenantId && approval.Id == approvalId,
                cancellationToken)
            .ConfigureAwait(false);

        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.ApprovalRequests
            .AsNoTracking()
            .Where(approval => approval.TenantId == tenantId
                && approval.EngagementId == engagementId
                && approval.Status == ApprovalStatus.Pending)
            .OrderBy(approval => approval.RequestedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<IReadOnlyList<ApprovalRequest>> ListForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.ApprovalRequests
            .AsNoTracking()
            .Where(approval => approval.TenantId == tenantId
                && approval.EngagementId == engagementId)
            .OrderByDescending(approval => approval.RequestedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task<int> CountPendingAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ApprovalRequests
            .AsNoTracking()
            .CountAsync(
                approval => approval.TenantId == tenantId
                    && approval.Status == ApprovalStatus.Pending,
                cancellationToken)
            .ConfigureAwait(false);

    public async Task<ApprovalRequest?> FindApprovedForActionAsync(
        string tenantId,
        Guid engagementId,
        string actionName,
        Trex.Domain.Governance.ActionClass actionClass,
        string targetHost,
        int targetPort,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ApprovalRequests
            .AsNoTracking()
            .Where(approval => approval.TenantId == tenantId
                && approval.EngagementId == engagementId
                && approval.ActionName == actionName
                && approval.ActionClass == actionClass
                && approval.TargetHost == targetHost
                && approval.TargetPort == targetPort
                && approval.Status == ApprovalStatus.Approved
                && approval.ExpiresAtUtc >= now)
            .OrderByDescending(approval => approval.DecidedAtUtc)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);

        dbContext.ApprovalRequests.Add(ApprovalRequestRecord.FromDomain(approval));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        ApprovalRequest approval,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);

        var record = await dbContext.ApprovalRequests
            .FirstOrDefaultAsync(
                candidate => candidate.TenantId == approval.TenantId && candidate.Id == approval.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Approval '{approval.Id}' was not found.");

        if (record.Revision != expectedRevision)
        {
            throw new ApprovalConcurrencyException(
                approval.Id,
                new InvalidOperationException("Stored revision does not match the expected revision."));
        }

        record.Status = approval.Status;
        record.DecidedBy = approval.DecidedBy;
        record.DecidedAtUtc = approval.DecidedAtUtc;
        record.DecisionReason = approval.DecisionReason;
        record.ConsumedAtUtc = approval.ConsumedAtUtc;
        record.Revision = approval.Revision;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ApprovalConcurrencyException(approval.Id, exception);
        }
    }
}