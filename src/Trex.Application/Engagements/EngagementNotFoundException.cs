namespace Trex.Application.Engagements;

/// <summary>Raised when an engagement does not exist in the caller's tenant.</summary>
public sealed class EngagementNotFoundException : Exception
{
    public EngagementNotFoundException(string tenantId, Guid engagementId)
        : base($"Engagement '{engagementId}' was not found in tenant '{tenantId}'.")
    {
        TenantId = tenantId;
        EngagementId = engagementId;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }
}