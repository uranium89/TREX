using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>
/// Tenant-scoped dashboard aggregation. Every query takes the caller tenant explicitly in
/// addition to the context query filter, so a filter regression cannot leak another tenant.
/// </summary>
public sealed class EfDashboardQueryService(TrexDbContext dbContext) : IDashboardQueryService
{
    public async Task<DashboardSummaryView> GetAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        var engagementCounts = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId)
            .GroupBy(engagement => engagement.State)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int Count(EngagementState state) =>
            engagementCounts.FirstOrDefault(item => item.Key == state)?.Count ?? 0;

        var pendingApprovals = await dbContext.ApprovalRequests
            .AsNoTracking()
            .CountAsync(
                approval => approval.TenantId == tenantId
                    && approval.Status == ApprovalStatus.Pending,
                cancellationToken)
            .ConfigureAwait(false);

        var findings = await dbContext.Findings
            .AsNoTracking()
            .Where(finding => finding.TenantId == tenantId
                && finding.Status != FindingStatus.Rejected)
            .Select(finding => new { finding.CvssScore, finding.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var critical = 0;
        var high = 0;
        var medium = 0;
        var low = 0;
        var info = 0;
        foreach (var finding in findings)
        {
            if (finding.CvssScore >= 9.0m)
            {
                critical++;
            }
            else if (finding.CvssScore >= 7.0m)
            {
                high++;
            }
            else if (finding.CvssScore >= 4.0m)
            {
                medium++;
            }
            else if (finding.CvssScore > 0m)
            {
                low++;
            }
            else
            {
                info++;
            }
        }

        var totalTokens = await dbContext.BudgetUsages
            .AsNoTracking()
            .Where(usage => usage.TenantId == tenantId && usage.Scope == BudgetScope.Engagement)
            .Select(usage => (long?)usage.TokensUsed)
            .SumAsync(cancellationToken)
            .ConfigureAwait(false) ?? 0;

        var activeWorkers = await dbContext.BudgetUsages
            .AsNoTracking()
            .CountAsync(
                usage => usage.TenantId == tenantId
                    && usage.Scope == BudgetScope.Worker
                    && usage.TokensUsed > 0,
                cancellationToken)
            .ConfigureAwait(false);

        var globalStop = await dbContext.StopStates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                stop => stop.TenantId == StopState.GlobalTenantId
                    && stop.Scope == StopScope.Global
                    && stop.EngagementId == Guid.Empty,
                cancellationToken)
            .ConfigureAwait(false);

        var active = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId
                && (engagement.State == EngagementState.Running
                    || engagement.State == EngagementState.Paused
                    || engagement.State == EngagementState.PendingApproval))
            .OrderByDescending(engagement => engagement.UpdatedAtUtc)
            .Take(12)
            .Select(engagement => new ActiveEngagementCard(
                engagement.Id,
                engagement.Name,
                engagement.State,
                engagement.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var recentAudit = await dbContext.AuditEntries
            .AsNoTracking()
            .Where(entry => entry.TenantId == tenantId)
            .OrderByDescending(entry => entry.Sequence)
            .Take(10)
            .Select(entry => new DashboardAuditRecord(
                entry.OccurredAtUtc,
                entry.ActorId,
                entry.Action,
                entry.EngagementId,
                entry.Outcome.ToString()))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new DashboardSummaryView(
            new EngagementCountsByState(
                Count(EngagementState.Draft),
                Count(EngagementState.PendingApproval),
                Count(EngagementState.Approved),
                Count(EngagementState.Running),
                Count(EngagementState.Paused),
                Count(EngagementState.Completed),
                Count(EngagementState.Aborted)),
            pendingApprovals,
            new FindingSeveritySummary(
                critical,
                high,
                medium,
                low,
                info,
                findings.Count(finding => finding.Status == FindingStatus.Verified),
                findings.Count(finding => finding.Status == FindingStatus.Proposed)),
            totalTokens,
            activeWorkers,
            globalStop?.IsStopped == true,
            globalStop?.IsStopped == true ? globalStop.Reason : null,
            active,
            recentAudit);
    }
}