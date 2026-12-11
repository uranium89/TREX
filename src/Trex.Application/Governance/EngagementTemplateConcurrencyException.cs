namespace Trex.Application.Governance;

/// <summary>Raised when a template update races another writer.</summary>
public sealed class EngagementTemplateConcurrencyException : Exception
{
    public EngagementTemplateConcurrencyException(Guid templateId, Exception innerException)
        : base($"Engagement template '{templateId}' was modified concurrently.", innerException)
    {
        TemplateId = templateId;
    }

    public Guid TemplateId { get; }
}