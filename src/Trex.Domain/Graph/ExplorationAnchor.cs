namespace Trex.Domain.Graph;

/// <summary>Links an exploration record to an asset with provenance/evidence references.</summary>
public sealed record ExplorationAnchor
{
    private ExplorationAnchor(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid nodeId,
        Guid assetId,
        string? evidenceReference,
        string provenance)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        NodeId = nodeId;
        AssetId = assetId;
        EvidenceReference = evidenceReference;
        Provenance = provenance;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid NodeId { get; }

    public Guid AssetId { get; }

    public string? EvidenceReference { get; }

    public string Provenance { get; }

    public static ExplorationAnchor Create(
        string tenantId,
        Guid engagementId,
        Guid nodeId,
        Guid assetId,
        string? evidenceReference,
        string provenance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(provenance, nameof(provenance));
        if (nodeId == Guid.Empty || assetId == Guid.Empty)
        {
            throw new ArgumentException("Anchors require a node and an asset.");
        }

        if (provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("provenance is too long.", nameof(provenance));
        }

        if (evidenceReference is not null && evidenceReference.Trim().Length > 500)
        {
            throw new ArgumentException("evidenceReference is too long.", nameof(evidenceReference));
        }

        var normalizedEvidence = string.IsNullOrWhiteSpace(evidenceReference)
            ? null
            : evidenceReference.Trim();
        var id = GraphIdentity.Create(
            tenantId,
            engagementId.ToString("D"),
            "anchor",
            nodeId.ToString("D"),
            assetId.ToString("D"),
            normalizedEvidence ?? string.Empty);

        return new ExplorationAnchor(
            id,
            tenantId.Trim(),
            engagementId,
            nodeId,
            assetId,
            normalizedEvidence,
            provenance.Trim());
    }

    public static ExplorationAnchor Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        Guid nodeId,
        Guid assetId,
        string? evidenceReference,
        string provenance) =>
        new(id, tenantId, engagementId, nodeId, assetId, evidenceReference, provenance);
}