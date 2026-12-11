using Trex.Domain.Graph;

namespace Trex.Infrastructure.Graph;

public sealed class GraphAssetRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public AssetType Type { get; set; }
    public string Value { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string? Provenance { get; set; }
    public DateTimeOffset DiscoveredAtUtc { get; set; }

    public static GraphAssetRecord FromDomain(Asset asset) => new()
    {
        Id = asset.Id,
        TenantId = asset.TenantId,
        EngagementId = asset.EngagementId,
        Type = asset.Type,
        Value = asset.Value,
        Source = asset.Source,
        Provenance = asset.Provenance,
        DiscoveredAtUtc = asset.DiscoveredAtUtc
    };

    public Asset ToDomain() => Asset.Rehydrate(
        Id, TenantId, EngagementId, Type, Value, Source, Provenance, DiscoveredAtUtc);
}

public sealed class GraphAssetEdgeRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid FromAssetId { get; set; }
    public Guid ToAssetId { get; set; }
    public AssetRelationship Relationship { get; set; }
    public string? Provenance { get; set; }

    public static GraphAssetEdgeRecord FromDomain(AssetEdge edge) => new()
    {
        Id = edge.Id,
        TenantId = edge.TenantId,
        EngagementId = edge.EngagementId,
        FromAssetId = edge.FromAssetId,
        ToAssetId = edge.ToAssetId,
        Relationship = edge.Relationship,
        Provenance = edge.Provenance
    };

    public AssetEdge ToDomain() => AssetEdge.Rehydrate(
        Id, TenantId, EngagementId, FromAssetId, ToAssetId, Relationship, Provenance);
}

public sealed class GraphExplorationNodeRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public ExplorationNodeType Type { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public ExplorationCoverage Coverage { get; set; }
    public string? Provenance { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public static GraphExplorationNodeRecord FromDomain(ExplorationNode node) => new()
    {
        Id = node.Id,
        TenantId = node.TenantId,
        EngagementId = node.EngagementId,
        Type = node.Type,
        Key = node.Key,
        Label = node.Label,
        Coverage = node.Coverage,
        Provenance = node.Provenance,
        CreatedAtUtc = node.CreatedAtUtc,
        UpdatedAtUtc = node.UpdatedAtUtc
    };

    public ExplorationNode ToDomain() => ExplorationNode.Rehydrate(
        Id, TenantId, EngagementId, Type, Key, Label, Coverage, Provenance, CreatedAtUtc, UpdatedAtUtc);
}

public sealed class GraphExplorationEdgeRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid FromNodeId { get; set; }
    public Guid ToNodeId { get; set; }
    public ExplorationEdgeType EdgeType { get; set; }
    public string? Provenance { get; set; }

    public static GraphExplorationEdgeRecord FromDomain(ExplorationEdge edge) => new()
    {
        Id = edge.Id,
        TenantId = edge.TenantId,
        EngagementId = edge.EngagementId,
        FromNodeId = edge.FromNodeId,
        ToNodeId = edge.ToNodeId,
        EdgeType = edge.EdgeType,
        Provenance = edge.Provenance
    };

    public ExplorationEdge ToDomain() => ExplorationEdge.Rehydrate(
        Id, TenantId, EngagementId, FromNodeId, ToNodeId, EdgeType, Provenance);
}

public sealed class GraphAnchorRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid NodeId { get; set; }
    public Guid AssetId { get; set; }
    public string? EvidenceReference { get; set; }
    public string Provenance { get; set; } = string.Empty;

    public static GraphAnchorRecord FromDomain(ExplorationAnchor anchor) => new()
    {
        Id = anchor.Id,
        TenantId = anchor.TenantId,
        EngagementId = anchor.EngagementId,
        NodeId = anchor.NodeId,
        AssetId = anchor.AssetId,
        EvidenceReference = anchor.EvidenceReference,
        Provenance = anchor.Provenance
    };

    public ExplorationAnchor ToDomain() => ExplorationAnchor.Rehydrate(
        Id, TenantId, EngagementId, NodeId, AssetId, EvidenceReference, Provenance);
}