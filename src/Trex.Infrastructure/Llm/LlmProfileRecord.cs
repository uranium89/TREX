namespace Trex.Infrastructure.Llm;

public sealed class LlmProfileRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ProviderKind { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string? BaseUrl { get; set; }
    public string? ProtectedApiKey { get; set; }
    public string KeySuffix { get; set; } = string.Empty;
    public int RequestsPerMinute { get; set; }
    public int RequestsPerSecond { get; set; }
    public int Priority { get; set; }
    public string ThinkingMode { get; set; } = string.Empty;
    public bool IsActiveDefault { get; set; }
    public DateTimeOffset? CircuitTrippedUntilUtc { get; set; }
    public int FailureCount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class EngagementLlmProfileRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public string ProfileIdsJson { get; set; } = "[]";
    public bool RotateWorkers { get; set; }
}