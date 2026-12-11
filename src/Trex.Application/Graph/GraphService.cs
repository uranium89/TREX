using Trex.Domain.Graph;

namespace Trex.Application.Graph;

/// <summary>
/// Application-owned graph recording. Identifiers and edges are deterministic; the service
/// never accepts model-selected ids. Coverage is always reported as partial unless evidence
/// explicitly supports a different claim.
/// </summary>
public sealed class GraphService
{
    private readonly IGraphRepository _repository;

    public GraphService(IGraphRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default) =>
        _repository.AddAssetAsync(asset, cancellationToken);

    public Task<AssetEdge> AddAssetEdgeAsync(
        AssetEdge edge,
        CancellationToken cancellationToken = default) =>
        _repository.AddAssetEdgeAsync(edge, cancellationToken);

    public Task<ExplorationNode> UpsertNodeAsync(
        ExplorationNode node,
        CancellationToken cancellationToken = default) =>
        _repository.UpsertNodeAsync(node, cancellationToken);

    public Task<ExplorationEdge> AddExplorationEdgeAsync(
        ExplorationEdge edge,
        CancellationToken cancellationToken = default) =>
        _repository.AddExplorationEdgeAsync(edge, cancellationToken);

    public Task<ExplorationAnchor> AddAnchorAsync(
        ExplorationAnchor anchor,
        CancellationToken cancellationToken = default) =>
        _repository.AddAnchorAsync(anchor, cancellationToken);

    public Task<GraphSnapshot> GetSnapshotAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.GetSnapshotAsync(tenantId, engagementId, cancellationToken);

    public async Task<CoverageReport> GetCoverageAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _repository
            .GetSnapshotAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var goals = snapshot.Nodes
            .Where(node => node.Type == ExplorationNodeType.Goal)
            .Select(node => new CoverageItem(
                node.Id,
                node.Label,
                node.Coverage,
                node.Provenance))
            .ToArray();

        var nodeById = snapshot.Nodes.ToDictionary(node => node.Id);
        var anchorsByAsset = snapshot.Anchors
            .GroupBy(anchor => anchor.AssetId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var assets = snapshot.Assets
            .Select(asset =>
            {
                var coverage = ExplorationCoverage.Unexplored;
                if (anchorsByAsset.TryGetValue(asset.Id, out var anchors))
                {
                    foreach (var anchor in anchors)
                    {
                        if (nodeById.TryGetValue(anchor.NodeId, out var node))
                        {
                            coverage = ExplorationNode.MergeCoverage(coverage, node.Coverage);
                        }
                    }
                }

                return new CoverageItem(asset.Id, $"{asset.Type}:{asset.Value}", coverage, asset.Provenance);
            })
            .ToArray();

        return new CoverageReport(
            goals,
            assets,
            IsComplete: false,
            Notes: "Coverage is derived only from persisted exploration anchors and evidence. "
                + "Unexplored or unknown data is not proof that a target was tested or safe.");
    }
}