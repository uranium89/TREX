using System.Text.Json;

using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.Infrastructure.Tools;

public sealed class McpServerRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public int Version { get; set; }
    public bool IsEnabled { get; set; }
    public long Revision { get; set; }
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public static McpServerRecord FromDomain(McpServerDefinition server) => new()
    {
        Id = server.Id,
        TenantId = server.TenantId,
        Name = server.Name,
        Endpoint = server.Endpoint.ToString(),
        Version = server.Version,
        IsEnabled = server.IsEnabled,
        Revision = server.Revision,
        ApprovedBy = server.ApprovedBy,
        ApprovedAtUtc = server.ApprovedAtUtc,
        CreatedAtUtc = server.CreatedAtUtc
    };

    public McpServerDefinition ToDomain() => McpServerDefinition.Rehydrate(
        Id, TenantId, Name, new Uri(Endpoint), Version, IsEnabled, Revision,
        ApprovedBy, ApprovedAtUtc, CreatedAtUtc);
}

public sealed class ToolDefinitionRecord
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Description { get; set; } = string.Empty;
    public ActionClass ActionClass { get; set; }
    public string ParametersSchemaJson { get; set; } = "{}";
    public Guid McpServerId { get; set; }
    public string RemoteName { get; set; } = string.Empty;
    public string TargetHostArgument { get; set; } = string.Empty;
    public string TargetPortArgument { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public long Revision { get; set; }
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public static ToolDefinitionRecord FromDomain(ToolDefinition tool) => new()
    {
        Id = tool.Id,
        TenantId = tool.TenantId,
        Name = tool.Name,
        Version = tool.Version,
        Description = tool.Description,
        ActionClass = tool.ActionClass,
        ParametersSchemaJson = tool.ParametersSchema.GetRawText(),
        McpServerId = tool.McpServerId,
        RemoteName = tool.RemoteName,
        TargetHostArgument = tool.TargetHostArgument,
        TargetPortArgument = tool.TargetPortArgument,
        IsEnabled = tool.IsEnabled,
        Revision = tool.Revision,
        ApprovedBy = tool.ApprovedBy,
        ApprovedAtUtc = tool.ApprovedAtUtc,
        CreatedAtUtc = tool.CreatedAtUtc
    };

    public ToolDefinition ToDomain() => ToolDefinition.Rehydrate(
        Id,
        TenantId,
        Name,
        Version,
        Description,
        ActionClass,
        JsonDocument.Parse(ParametersSchemaJson).RootElement.Clone(),
        McpServerId,
        RemoteName,
        TargetHostArgument,
        TargetPortArgument,
        IsEnabled,
        Revision,
        ApprovedBy,
        ApprovedAtUtc,
        CreatedAtUtc);
}

public sealed class ToolAllowlistRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid ToolId { get; set; }
    public int ToolVersion { get; set; }
    public bool IsEnabled { get; set; }
    public long Revision { get; set; }
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAtUtc { get; set; }

    public static ToolAllowlistRecord FromDomain(EngagementToolAllowlist allowlist) => new()
    {
        TenantId = allowlist.TenantId,
        EngagementId = allowlist.EngagementId,
        ToolId = allowlist.ToolId,
        ToolVersion = allowlist.ToolVersion,
        IsEnabled = allowlist.IsEnabled,
        Revision = allowlist.Revision,
        ApprovedBy = allowlist.ApprovedBy,
        ApprovedAtUtc = allowlist.ApprovedAtUtc
    };

    public EngagementToolAllowlist ToDomain() => EngagementToolAllowlist.Rehydrate(
        TenantId, EngagementId, ToolId, ToolVersion, IsEnabled, Revision,
        ApprovedBy, ApprovedAtUtc);
}