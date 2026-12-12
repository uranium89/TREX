using Trex.Domain.Governance;

namespace Trex.Application.Registry;

public sealed record AgentDefinitionView(
    Guid Id,
    string Key,
    string DisplayName,
    string Description,
    bool IsBuiltIn,
    string SystemPrompt,
    string? ModelProfileId,
    IReadOnlyList<Guid> BoundMcpIds,
    IReadOnlyList<Guid> BoundSkillIds,
    IReadOnlyList<Guid> BoundToolIds,
    DateTimeOffset UpdatedAtUtc);

public sealed record CreateAgentDefinitionRequest(
    string Key,
    string DisplayName,
    string Description,
    string SystemPrompt,
    string? ModelProfileId = null,
    IReadOnlyList<Guid>? BoundMcpIds = null,
    IReadOnlyList<Guid>? BoundSkillIds = null,
    IReadOnlyList<Guid>? BoundToolIds = null);

public sealed record SkillDefinitionView(
    Guid Id,
    string Name,
    string Description,
    string ContentMarkdown,
    bool Enabled,
    DateTimeOffset UpdatedAtUtc);

public sealed record CreateSkillDefinitionRequest(
    string Name,
    string Description,
    string ContentMarkdown,
    bool Enabled = true);

public sealed record McpServerView(
    Guid Id,
    string Name,
    string Endpoint,
    int Version,
    bool IsEnabled,
    string ApprovedBy,
    DateTimeOffset ApprovedAtUtc);

public sealed record RegisterMcpServerRequest(
    string Name,
    string Endpoint,
    int Version,
    bool Enabled = true);

public sealed record CustomToolView(
    Guid Id,
    string Name,
    int Version,
    string Description,
    string ActionClass,
    Guid McpServerId,
    string RemoteName,
    bool IsEnabled,
    string ApprovedBy,
    DateTimeOffset CreatedAtUtc);

public sealed record RegisterCustomToolRequest(
    string Name,
    int Version,
    string Description,
    ActionClass ActionClass,
    Guid McpServerId,
    string RemoteName,
    string TargetHostArgument,
    string TargetPortArgument,
    string ParametersSchemaJson,
    bool Enabled = true);

public sealed record BuiltInToolView(
    string Name,
    string Reference,
    string Purpose);

public sealed record SystemToolsView(
    IReadOnlyList<BuiltInToolView> BuiltIn,
    IReadOnlyList<CustomToolView> Custom);

public interface ISystemRegistryStore
{
    Task<IReadOnlyList<AgentDefinitionView>> ListAgentsAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<AgentDefinitionView?> FindAgentAsync(
        string tenantId,
        Guid agentId,
        CancellationToken cancellationToken = default);

    Task<AgentDefinitionView> AddAgentAsync(
        string tenantId,
        CreateAgentDefinitionRequest request,
        bool builtIn,
        CancellationToken cancellationToken = default);

    Task<AgentDefinitionView?> UpdateAgentAsync(
        string tenantId,
        Guid agentId,
        CreateAgentDefinitionRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAgentAsync(
        string tenantId,
        Guid agentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SkillDefinitionView>> ListSkillsAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<SkillDefinitionView> AddSkillAsync(
        string tenantId,
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default);

    Task<SkillDefinitionView?> UpdateSkillAsync(
        string tenantId,
        Guid skillId,
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteSkillAsync(
        string tenantId,
        Guid skillId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteMcpServerAsync(
        string tenantId,
        Guid serverId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteCustomToolAsync(
        string tenantId,
        Guid toolId,
        CancellationToken cancellationToken = default);
}