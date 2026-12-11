namespace Trex.Domain.Graph;

/// <summary>Typed relationship between exploration nodes.</summary>
public sealed record ExplorationEdge
{
    private ExplorationEdge(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid fromNodeId,
        Guid toNodeId,
        ExplorationEdgeType edgeType,
        string? provenance)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        FromNodeId = fromNodeId;
        ToNodeId = toNodeId;
        EdgeType = edgeType;
        Provenance = provenance;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid FromNodeId { get; }

    public Guid ToNodeId { get; }

    public ExplorationEdgeType EdgeType { get; }

    public string? Provenance { get; }

    public static ExplorationEdge Create(
        string tenantId,
        Guid engagementId,
        Guid fromNodeId,
        Guid toNodeId,
        ExplorationEdgeType edgeType,
        string? provenance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        if (fromNodeId == Guid.Empty || toNodeId == Guid.Empty || fromNodeId == toNodeId)
        {
            throw new ArgumentException("Exploration edges require two distinct node ids.");
        }

        if (!Enum.IsDefined(edgeType))
        {
            throw new ArgumentException("Unknown exploration edge type.", nameof(edgeType));
        }

        if (provenance is not null && provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("provenance is too long.", nameof(provenance));
        }

        var id = GraphIdentity.Create(
            tenantId,
            engagementId.ToString("D"),
            "exploration-edge",
            fromNodeId.ToString("D"),
            toNodeId.ToString("D"),
            edgeType.ToString());

        return new ExplorationEdge(
            id,
            tenantId.Trim(),
            engagementId,
            fromNodeId,
            toNodeId,
            edgeType,
            string.IsNullOrWhiteSpace(provenance) ? null : provenance.Trim());
    }

    public static ExplorationEdge Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid fromNodeId,
        Guid toNodeId,
        ExplorationEdgeType edgeType,
        string? provenance) =>
        new(id, tenantId, engagementId, fromNodeId, toNodeId, edgeType, provenance);
}