namespace Trex.Infrastructure.Llm;

/// <summary>Sticky provider selection for one intent across retries and restarts.</summary>
public sealed class LlmProviderSelectionRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid EngagementId { get; set; }

    public string IntentId { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }
}