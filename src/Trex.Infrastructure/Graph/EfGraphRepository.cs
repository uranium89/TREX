using Microsoft.EntityFrameworkCore;

using Trex.Application.Graph;
using Trex.Domain.Graph;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Graph;

/// <summary>Tenant/engagement-scoped graph store with deterministic deduplication.</summary>
public sealed class EfGraphRepository(TrexDbContext dbContext) : IGraphRepository
{
    public async Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);

        var existing = await dbContext.GraphAssets
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == asset.TenantId
                    && item.EngagementId == asset.EngagementId
                    && item.Id == asset.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing.ToDomain();
        }

        dbContext.GraphAssets.Add(GraphAssetRecord.FromDomain(asset));
        await SaveDedupAsync(() => dbContext.GraphAssets
            .AsNoTracking()
            .FirstAsync(item => item.TenantId == asset.TenantId
                && item.EngagementId == asset.EngagementId
                && item.Id == asset.Id, cancellationToken), cancellationToken).ConfigureAwait(false);

        return asset;
    }

    public async Task<AssetEdge> AddAssetEdgeAsync(
        AssetEdge edge,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edge);

        var existing = await dbContext.GraphAssetEdges
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == edge.TenantId
                    && item.EngagementId == edge.EngagementId
                    && item.Id == edge.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing.ToDomain();
        }

        dbContext.GraphAssetEdges.Add(GraphAssetEdgeRecord.FromDomain(edge));
        await SaveDedupAsync(() => dbContext.GraphAssetEdges
            .AsNoTracking()
            .FirstAsync(item => item.TenantId == edge.TenantId
                && item.EngagementId == edge.EngagementId
                && item.Id == edge.Id, cancellationToken), cancellationToken).ConfigureAwait(false);

        return edge;
    }

    public async Task<ExplorationNode> UpsertNodeAsync(
        ExplorationNode node,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);

        var existing = await dbContext.GraphExplorationNodes
            .FirstOrDefaultAsync(
                item => item.TenantId == node.TenantId
                    && item.EngagementId == node.EngagementId
                    && item.Id == node.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            dbContext.GraphExplorationNodes.Add(GraphExplorationNodeRecord.FromDomain(node));
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return node;
        }

        var merged = existing.ToDomain().Merge(
            node.Coverage,
            node.Provenance,
            DateTimeOffset.UtcNow);
        existing.Coverage = merged.Coverage;
        existing.Provenance = merged.Provenance;
        existing.UpdatedAtUtc = merged.UpdatedAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return merged;
    }

    public async Task<ExplorationEdge> AddExplorationEdgeAsync(
        ExplorationEdge edge,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edge);

        var existing = await dbContext.GraphExplorationEdges
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == edge.TenantId
                    && item.EngagementId == edge.EngagementId
                    && item.Id == edge.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing.ToDomain();
        }

        dbContext.GraphExplorationEdges.Add(GraphExplorationEdgeRecord.FromDomain(edge));
        await SaveDedupAsync(() => dbContext.GraphExplorationEdges
            .AsNoTracking()
            .FirstAsync(item => item.TenantId == edge.TenantId
                && item.EngagementId == edge.EngagementId
                && item.Id == edge.Id, cancellationToken), cancellationToken).ConfigureAwait(false);

        return edge;
    }

    public async Task<ExplorationAnchor> AddAnchorAsync(
        ExplorationAnchor anchor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(anchor);

        var existing = await dbContext.GraphAnchors
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == anchor.TenantId
                    && item.EngagementId == anchor.EngagementId
                    && item.Id == anchor.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing.ToDomain();
        }

        dbContext.GraphAnchors.Add(GraphAnchorRecord.FromDomain(anchor));
        await SaveDedupAsync(() => dbContext.GraphAnchors
            .AsNoTracking()
            .FirstAsync(item => item.TenantId == anchor.TenantId
                && item.EngagementId == anchor.EngagementId
                && item.Id == anchor.Id, cancellationToken), cancellationToken).ConfigureAwait(false);

        return anchor;
    }

    public async Task<GraphSnapshot> GetSnapshotAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var assets = await dbContext.GraphAssets
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var assetEdges = await dbContext.GraphAssetEdges
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var nodes = await dbContext.GraphExplorationNodes
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var nodeEdges = await dbContext.GraphExplorationEdges
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var anchors = await dbContext.GraphAnchors
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new GraphSnapshot(
            assets.Select(item => item.ToDomain()).ToArray(),
            assetEdges.Select(item => item.ToDomain()).ToArray(),
            nodes.Select(item => item.ToDomain()).ToArray(),
            nodeEdges.Select(item => item.ToDomain()).ToArray(),
            anchors.Select(item => item.ToDomain()).ToArray());
    }

    private async Task SaveDedupAsync<T>(
        Func<Task<T>> loadExisting,
        CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            dbContext.ChangeTracker.Clear();
            _ = await loadExisting().ConfigureAwait(false);
        }
    }
}