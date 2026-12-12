using Microsoft.EntityFrameworkCore;

using Trex.Application.Graph;
using Trex.Domain.Graph;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Graph;

public sealed class EfGlobalAssetCatalog(TrexDbContext dbContext) : IGlobalAssetCatalog
{
    public async Task<AssetSearchPage> SearchAsync(
        string tenantId,
        AssetSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var filter = AssetDslFilter.Parse(query.Dsl);
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 50;

        var source = dbContext.GraphAssets
            .AsNoTracking()
            .Where(asset => asset.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(filter.Type))
        {
            if (!Enum.TryParse<AssetType>(filter.Type, true, out var type))
            {
                return new AssetSearchPage(
                    [], 0, page, pageSize,
                    $"type:{filter.Type} (no such asset type)");
            }

            source = source.Where(asset => asset.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(filter.Value))
        {
            source = source.Where(asset => asset.Value.Contains(filter.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            source = source.Where(asset => asset.Source.Contains(filter.Source));
        }

        if (!string.IsNullOrWhiteSpace(filter.FreeText))
        {
            source = source.Where(asset =>
                asset.Value.Contains(filter.FreeText)
                || asset.Source.Contains(filter.FreeText)
                || (asset.Provenance != null && asset.Provenance.Contains(filter.FreeText)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Engagement))
        {
            var engagementIds = dbContext.Engagements
                .AsNoTracking()
                .Where(engagement => engagement.TenantId == tenantId
                    && (engagement.Name.Contains(filter.Engagement)
                        || engagement.Id.ToString().Contains(filter.Engagement)))
                .Select(engagement => engagement.Id);
            source = source.Where(asset => engagementIds.Contains(asset.EngagementId));
        }

        var total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await source
            .OrderBy(asset => asset.Type)
            .ThenBy(asset => asset.Value)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ids = rows.Select(asset => asset.Id).ToArray();
        var engagementIdsForRows = rows.Select(asset => asset.EngagementId).Distinct().ToArray();
        var names = await dbContext.Engagements
            .AsNoTracking()
            .Where(engagement => engagement.TenantId == tenantId
                && engagementIdsForRows.Contains(engagement.Id))
            .ToDictionaryAsync(engagement => engagement.Id, engagement => engagement.Name, cancellationToken)
            .ConfigureAwait(false);

        var edges = await dbContext.GraphAssetEdges
            .AsNoTracking()
            .Where(edge => edge.TenantId == tenantId
                && (ids.Contains(edge.FromAssetId) || ids.Contains(edge.ToAssetId)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var parents = edges
            .Where(edge => edge.Relationship == AssetRelationship.Contains
                && ids.Contains(edge.ToAssetId))
            .GroupBy(edge => edge.ToAssetId)
            .ToDictionary(group => group.Key, group => group.First().FromAssetId);
        var edgeCounts = edges
            .SelectMany(edge => new[] { edge.FromAssetId, edge.ToAssetId })
            .Where(ids.Contains)
            .GroupBy(id => id)
            .ToDictionary(group => group.Key, group => group.Count());

        var items = rows.Select(asset => new GlobalAssetItem(
            asset.Id,
            asset.EngagementId,
            names.GetValueOrDefault(asset.EngagementId, string.Empty),
            asset.Type,
            asset.Value,
            asset.Source,
            asset.Provenance,
            parents.GetValueOrDefault(asset.Id) is { } parent && parent != Guid.Empty
                ? parent
                : null,
            edgeCounts.GetValueOrDefault(asset.Id),
            asset.DiscoveredAtUtc)).ToArray();

        var parsed = string.Join(
            " · ",
            new[]
            {
                filter.Type is null ? null : $"type:{filter.Type}",
                filter.Value is null ? null : $"value:{filter.Value}",
                filter.Engagement is null ? null : $"engagement:{filter.Engagement}",
                filter.Source is null ? null : $"source:{filter.Source}",
                filter.FreeText
            }.Where(item => item is not null));
        return new AssetSearchPage(
            items, total, page, pageSize, string.IsNullOrEmpty(parsed) ? null : parsed);
    }
}