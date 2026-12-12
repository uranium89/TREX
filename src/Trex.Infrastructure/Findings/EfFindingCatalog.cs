using Microsoft.EntityFrameworkCore;

using Trex.Application.Findings;
using Trex.Domain.Findings;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Findings;

/// <summary>Tenant-scoped cross-engagement finding list for the operator workspace.</summary>
public sealed class EfFindingCatalog(TrexDbContext dbContext) : IFindingCatalog
{
    public async Task<FindingPage> SearchAsync(
        string tenantId,
        FindingSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 20;

        var candidates = dbContext.Findings
            .AsNoTracking()
            .Where(finding => finding.TenantId == tenantId);
        if (query.EngagementId is { } engagementId)
        {
            candidates = candidates.Where(finding => finding.EngagementId == engagementId);
        }

        if (query.Status is { } status)
        {
            candidates = candidates.Where(finding => finding.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var search = query.Q.Trim();
            candidates = candidates.Where(finding =>
                finding.Title.Contains(search)
                || finding.Summary.Contains(search)
                || finding.AffectedHost.Contains(search)
                || (finding.CweId != null && finding.CweId.Contains(search)));
        }

        var rows = await candidates.ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(query.Severity))
        {
            rows = rows
                .Where(finding => string.Equals(
                    FindingSeverity.Bucket(finding.CvssScore),
                    query.Severity.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var engagementIds = rows.Select(finding => finding.EngagementId).Distinct().ToArray();
        var names = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId
                && engagementIds.Contains(engagement.Id))
            .ToDictionaryAsync(engagement => engagement.Id, engagement => engagement.Name, cancellationToken)
            .ConfigureAwait(false);

        var findingIds = rows.Select(finding => finding.Id).Distinct().ToArray();
        var evidences = await dbContext.FindingEvidence
            .AsNoTracking()
            .Where(evidence => evidence.TenantId == tenantId && findingIds.Contains(evidence.FindingId))
            .GroupBy(evidence => evidence.FindingId)
            .Select(group => new { FindingId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.FindingId, item => item.Count, cancellationToken)
            .ConfigureAwait(false);
        var retests = await dbContext.FindingRetests
            .AsNoTracking()
            .Where(retest => retest.TenantId == tenantId && findingIds.Contains(retest.FindingId))
            .GroupBy(retest => retest.FindingId)
            .Select(group => new
            {
                FindingId = group.Key,
                Count = group.Count(),
                Latest = group
                    .OrderByDescending(item => item.RetestedAtUtc)
                    .Select(item => item.Result)
                    .FirstOrDefault()
            })
            .ToDictionaryAsync(
                item => item.FindingId,
                item => new { item.Count, item.Latest },
                cancellationToken)
            .ConfigureAwait(false);

        var total = rows.Count;
        var items = rows
            .OrderByDescending(finding => finding.UpdatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(finding =>
            {
                var retest = retests.GetValueOrDefault(finding.Id);
                return new FindingListItem(
                    finding.Id,
                    finding.EngagementId,
                    names.GetValueOrDefault(finding.EngagementId, string.Empty),
                    finding.Title,
                    finding.Status,
                    finding.CvssScore,
                    FindingSeverity.Bucket(finding.CvssScore),
                    finding.CweId,
                    finding.AffectedHost,
                    finding.AffectedPort,
                    finding.UpdatedAtUtc,
                    evidences.GetValueOrDefault(finding.Id),
                    retest?.Count ?? 0,
                    retest?.Latest.ToString());
            })
            .ToArray();

        return new FindingPage(items, total, page, pageSize);
    }

    public async Task<FindingListItem?> FindListItemAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken = default)
    {
        return await FindDirectAsync(tenantId, findingId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FindingListItem?> FindDirectAsync(
        string tenantId,
        Guid findingId,
        CancellationToken cancellationToken)
    {
        var finding = await dbContext.Findings
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == findingId,
                cancellationToken)
            .ConfigureAwait(false);
        if (finding is null)
        {
            return null;
        }

        var engagementName = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId
                && engagement.Id == finding.EngagementId)
            .Select(engagement => engagement.Name)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) ?? string.Empty;
        var evidenceCount = await dbContext.FindingEvidence
            .AsNoTracking()
            .CountAsync(
                evidence => evidence.TenantId == tenantId && evidence.FindingId == findingId,
                cancellationToken)
            .ConfigureAwait(false);
        var retest = await dbContext.FindingRetests
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.FindingId == findingId)
            .OrderByDescending(item => item.RetestedAtUtc)
            .Select(item => new { item.Result })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        var retestCount = await dbContext.FindingRetests
            .AsNoTracking()
            .CountAsync(
                item => item.TenantId == tenantId && item.FindingId == findingId,
                cancellationToken)
            .ConfigureAwait(false);

        return new FindingListItem(
            finding.Id,
            finding.EngagementId,
            engagementName,
            finding.Title,
            finding.Status,
            finding.CvssScore,
            FindingSeverity.Bucket(finding.CvssScore),
            finding.CweId,
            finding.AffectedHost,
            finding.AffectedPort,
            finding.UpdatedAtUtc,
            evidenceCount,
            retestCount,
            retest?.Result.ToString());
    }

    public async Task<IReadOnlyList<EngagementRetestItem>> ListRetestsForEngagementAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var retests = await (from retest in dbContext.FindingRetests.AsNoTracking()
                             join finding in dbContext.Findings.AsNoTracking()
                                 on retest.FindingId equals finding.Id
                             where retest.TenantId == tenantId
                                 && finding.TenantId == tenantId
                                 && finding.EngagementId == engagementId
                             orderby retest.RetestedAtUtc descending
                             select new EngagementRetestItem(
                                 retest.Id,
                                 finding.Id,
                                 finding.Title,
                                 retest.Result.ToString(),
                                 retest.RetestedAtUtc,
                                 retest.RoeReference,
                                 retest.Method,
                                 retest.ToolVersion,
                                 retest.ActorId,
                                 retest.Notes))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return retests;
    }
}