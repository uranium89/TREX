namespace Trex.Domain.Graph;

/// <summary>Directed asset relationship with deterministic application-owned identity.</summary>
public sealed record AssetEdge
{
    private AssetEdge(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid fromAssetId,
        Guid toAssetId,
        AssetRelationship relationship,
        string? provenance)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        FromAssetId = fromAssetId;
        ToAssetId = toAssetId;
        Relationship = relationship;
        Provenance = provenance;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid FromAssetId { get; }

    public Guid ToAssetId { get; }

    public AssetRelationship Relationship { get; }

    public string? Provenance { get; }

    public static AssetEdge Create(
        string tenantId,
        Guid engagementId,
        Guid fromAssetId,
        Guid toAssetId,
        AssetRelationship relationship,
        string? provenance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        if (fromAssetId == Guid.Empty || toAssetId == Guid.Empty)
        {
            throw new ArgumentException("Asset edges require two asset ids.");
        }

        if (fromAssetId == toAssetId)
        {
            throw new ArgumentException("Asset edges cannot be self-referential.", nameof(toAssetId));
        }

        if (!Enum.IsDefined(relationship))
        {
            throw new ArgumentException("Unknown asset relationship.", nameof(relationship));
        }

        if (provenance is not null && provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("provenance is too long.", nameof(provenance));
        }

        var id = GraphIdentity.Create(
            tenantId,
            engagementId.ToString("D"),
            "asset-edge",
            fromAssetId.ToString("D"),
            toAssetId.ToString("D"),
            relationship.ToString());

        return new AssetEdge(
            id,
            tenantId.Trim(),
            engagementId,
            fromAssetId,
            toAssetId,
            relationship,
            string.IsNullOrWhiteSpace(provenance) ? null : provenance.Trim());
    }

    public static AssetEdge Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid fromAssetId,
        Guid toAssetId,
        AssetRelationship relationship,
        string? provenance) =>
        new(id, tenantId, engagementId, fromAssetId, toAssetId, relationship, provenance);
}