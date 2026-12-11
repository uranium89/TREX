namespace Trex.Application.Governance;

/// <summary>Raised when a template does not exist in the caller's tenant.</summary>
public sealed class EngagementTemplateNotFoundException : Exception
{
    public EngagementTemplateNotFoundException(string tenantId, Guid templateId)
        : base($"Engagement template '{templateId}' was not found in tenant '{tenantId}'.")
    {
        TenantId = tenantId;
        TemplateId = templateId;
    }

    public string TenantId { get; }

    public Guid TemplateId { get; }
}