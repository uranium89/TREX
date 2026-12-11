using Trex.Domain.Graph;

namespace Trex.Application.Graph;

public sealed record GraphSnapshot(
    IReadOnlyList<Asset> Assets,
    IReadOnlyList<AssetEdge> AssetEdges,
    IReadOnlyList<ExplorationNode> Nodes,
    IReadOnlyList<ExplorationEdge> NodeEdges,
    IReadOnlyList<ExplorationAnchor> Anchors);

public sealed record CoverageItem(
    Guid Id,
    string Label,
    ExplorationCoverage Status,
    string? Provenance = null);

public sealed record CoverageReport(
    IReadOnlyList<CoverageItem> Goals,
    IReadOnlyList<CoverageItem> Assets,
    bool IsComplete,
    string Notes);

public interface IGraphRepository
{
    Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default);

    Task<AssetEdge> AddAssetEdgeAsync(AssetEdge edge, CancellationToken cancellationToken = default);

    Task<ExplorationNode> UpsertNodeAsync(
        ExplorationNode node,
        CancellationToken cancellationToken = default);

    Task<ExplorationEdge> AddExplorationEdgeAsync(
        ExplorationEdge edge,
        CancellationToken cancellationToken = default);

    Task<ExplorationAnchor> AddAnchorAsync(
        ExplorationAnchor anchor,
        CancellationToken cancellationToken = default);

    Task<GraphSnapshot> GetSnapshotAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);
}