using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

public sealed class EfGlobalApprovalQuery(TrexDbContext dbContext) : IGlobalApprovalQuery
{
    public async Task<ApprovalRecordPage> ListAsync(
        string tenantId,
        ApprovalRecordQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 20;
        var source = dbContext.ApprovalRequests
            .AsNoTracking()
            .Where(approval => approval.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (Enum.TryParse<ApprovalStatus>(query.Status, true, out var status))
            {
                source = source.Where(approval => approval.Status == status);
            }
        }

        if (!string.IsNullOrWhiteSpace(query.DecidedBy))
        {
            source = source.Where(approval => approval.DecidedBy == query.DecidedBy);
        }

        var total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        var records = await source
            .OrderByDescending(approval => approval.RequestedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = records
            .Select(record => record.ToDomain())
            .Select(approval => new Trex.Application.Governance.Contracts.ApprovalSummary(
                approval.Id,
                approval.EngagementId,
                approval.ActionName,
                approval.ActionClass,
                approval.TargetHost,
                approval.TargetPort,
                approval.RequestedBy,
                approval.RequestReason,
                approval.RequestedAtUtc,
                approval.ExpiresAtUtc,
                approval.Status,
                approval.DecidedBy,
                approval.DecidedAtUtc,
                approval.DecisionReason))
            .ToArray();
        return new ApprovalRecordPage(items, total, page, pageSize);
    }
}