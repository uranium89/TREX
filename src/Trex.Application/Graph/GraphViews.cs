using Trex.Domain.Graph;

namespace Trex.Application.Graph;

public sealed record GraphAssetView(
    Guid Id,
    AssetType Type,
    string Value,
    string Source,
    string? Provenance,
    DateTimeOffset DiscoveredAtUtc);

public sealed record GraphAssetEdgeView(
    Guid Id,
    Guid FromAssetId,
    Guid ToAssetId,
    AssetRelationship Relationship,
    string? Provenance);

public sealed record GraphNodeView(
    Guid Id,
    ExplorationNodeType Type,
    string Key,
    string Label,
    ExplorationCoverage Coverage,
    string? Provenance,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record GraphNodeEdgeView(
    Guid Id,
    Guid FromNodeId,
    Guid ToNodeId,
    ExplorationEdgeType EdgeType,
    string? Provenance);

public sealed record GraphAnchorView(
    Guid Id,
    Guid NodeId,
    Guid AssetId,
    string? EvidenceReference,
    string Provenance);

public sealed record GraphView(
    IReadOnlyList<GraphAssetView> Assets,
    IReadOnlyList<GraphAssetEdgeView> AssetEdges,
    IReadOnlyList<GraphNodeView> Nodes,
    IReadOnlyList<GraphNodeEdgeView> NodeEdges,
    IReadOnlyList<GraphAnchorView> Anchors);