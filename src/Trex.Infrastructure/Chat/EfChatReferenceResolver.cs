using Microsoft.EntityFrameworkCore;

using Trex.Application.Chat;
using Trex.Domain.Graph;
using Trex.Infrastructure.Evidence;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Chat;

public sealed class EfChatReferenceResolver(TrexDbContext dbContext) : IChatReferenceResolver
{
    public async Task<IReadOnlyList<ResolvedChatReference>> ResolveAsync(
        string tenantId,
        Guid? engagementId,
        IReadOnlyList<ChatReference> references,
        CancellationToken cancellationToken = default)
    {
        var resolved = new List<ResolvedChatReference>();
        foreach (var reference in references.DistinctBy(item => (item.Kind, item.Id)))
        {
            if (!Guid.TryParse(reference.Id, out var id))
            {
                continue;
            }

            switch (reference.Kind.ToLowerInvariant())
            {
                case "finding":
                    {
                        var record = await dbContext.Findings
                            .AsNoTracking()
                            .FirstOrDefaultAsync(finding => finding.TenantId == tenantId
                                && finding.Id == id
                                && (engagementId == null || finding.EngagementId == engagementId),
                                cancellationToken).ConfigureAwait(false);
                        if (record is not null)
                        {
                            resolved.Add(new ResolvedChatReference(
                                new ChatReference("finding", id.ToString("D"), record.Title),
                                record.AffectedHost));
                        }

                        break;
                    }
                case "asset":
                    {
                        var record = await dbContext.GraphAssets
                            .AsNoTracking()
                            .FirstOrDefaultAsync(asset => asset.TenantId == tenantId
                                && asset.Id == id
                                && (engagementId == null || asset.EngagementId == engagementId),
                                cancellationToken).ConfigureAwait(false);
                        if (record is not null)
                        {
                            resolved.Add(new ResolvedChatReference(
                                new ChatReference("asset", id.ToString("D"), record.Value),
                                record.Type is AssetType.Host or AssetType.IpAddress
                                    ? record.Value
                                    : null));
                        }

                        break;
                    }
                case "traffic":
                    {
                        var record = await dbContext.RecordedHttpFlows
                            .AsNoTracking()
                            .FirstOrDefaultAsync(flow => flow.TenantId == tenantId
                                && flow.Id == id
                                && (engagementId == null || flow.EngagementId == engagementId),
                                cancellationToken).ConfigureAwait(false);
                        if (record is not null)
                        {
                            resolved.Add(new ResolvedChatReference(
                                new ChatReference(
                                    "traffic",
                                    id.ToString("D"),
                                    $"{record.Method} {record.Path} ({record.Host})"),
                                record.Host));
                        }

                        break;
                    }
                case "engagement":
                    {
                        var record = await dbContext.Engagements
                            .AsNoTracking()
                            .FirstOrDefaultAsync(engagement => engagement.TenantId == tenantId
                                && engagement.Id == id,
                                cancellationToken).ConfigureAwait(false);
                        if (record is not null)
                        {
                            resolved.Add(new ResolvedChatReference(
                                new ChatReference("engagement", id.ToString("D"), record.Name),
                                null));
                        }

                        break;
                    }
            }
        }

        return resolved;
    }

    public async Task<IReadOnlyList<ChatReferenceItem>> SearchAsync(
        string tenantId,
        Guid? engagementId,
        string? query,
        CancellationToken cancellationToken = default)
    {
        var search = query?.Trim() ?? string.Empty;
        var items = new List<ChatReferenceItem>();

        var findings = await dbContext.Findings
            .AsNoTracking()
            .Where(finding => finding.TenantId == tenantId
                && (engagementId == null || finding.EngagementId == engagementId)
                && (search.Length == 0
                    || finding.Title.Contains(search)
                    || finding.AffectedHost.Contains(search)))
            .OrderByDescending(finding => finding.UpdatedAtUtc)
            .Take(8)
            .Select(finding => new ChatReferenceItem(
                "finding", finding.Id.ToString(), finding.Title, finding.AffectedHost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        items.AddRange(findings);

        var assets = await dbContext.GraphAssets
            .AsNoTracking()
            .Where(asset => asset.TenantId == tenantId
                && (engagementId == null || asset.EngagementId == engagementId)
                && (search.Length == 0 || asset.Value.Contains(search)))
            .OrderBy(asset => asset.Value)
            .Take(8)
            .Select(asset => new ChatReferenceItem(
                "asset", asset.Id.ToString(), asset.Value, asset.Type.ToString()))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        items.AddRange(assets);

        var flows = await dbContext.RecordedHttpFlows
            .AsNoTracking()
            .Where(flow => flow.TenantId == tenantId
                && (engagementId == null || flow.EngagementId == engagementId)
                && (search.Length == 0
                    || flow.Path.Contains(search)
                    || flow.Host.Contains(search)))
            .OrderByDescending(flow => flow.TimestampUtc)
            .Take(4)
            .Select(flow => new ChatReferenceItem(
                "traffic", flow.Id.ToString(), flow.Method + " " + flow.Path, flow.Host))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        items.AddRange(flows);

        return items;
    }
}