namespace Trex.Infrastructure.Registry;

public sealed class AgentDefinitionRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public string SystemPrompt { get; set; } = string.Empty;
    public string? ModelProfileId { get; set; }
    public string BoundMcpIdsJson { get; set; } = "[]";
    public string BoundSkillIdsJson { get; set; } = "[]";
    public string BoundToolIdsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class SkillDefinitionRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ContentMarkdown { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}