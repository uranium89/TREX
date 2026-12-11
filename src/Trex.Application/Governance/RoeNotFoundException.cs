namespace Trex.Application.Governance;

/// <summary>Raised when a requested RoE version does not exist for the engagement.</summary>
public sealed class RoeNotFoundException : Exception
{
    public RoeNotFoundException(string tenantId, Guid engagementId, int version)
        : base($"Rules of Engagement v{version} was not found for engagement '{engagementId}' in tenant '{tenantId}'.")
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        Version = version;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public int Version { get; }
}