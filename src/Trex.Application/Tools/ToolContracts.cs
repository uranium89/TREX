using System.Text.Json;

using Trex.Application.Engagements;
using Trex.Domain.Scope;
using Trex.Domain.Tools;

namespace Trex.Application.Tools;

public sealed record McpToolDescriptor(
    string Name,
    string Description,
    JsonElement InputSchema);

public sealed record McpCallResult(
    bool IsError,
    string Content);

public sealed class McpTransportException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IMcpClient
{
    Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        McpServerDefinition server,
        CancellationToken cancellationToken = default);

    Task<McpCallResult> CallToolAsync(
        McpServerDefinition server,
        string toolName,
        JsonElement arguments,
        CancellationToken cancellationToken = default);
}

public interface IToolRegistryRepository
{
    Task<McpServerDefinition?> FindServerAsync(
        string tenantId, Guid serverId, CancellationToken cancellationToken = default);

    Task<McpServerDefinition?> FindLatestServerAsync(
        string tenantId, string name, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
        string tenantId, CancellationToken cancellationToken = default);

    Task AddServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default);

    Task SaveServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default);

    Task<ToolDefinition?> FindToolAsync(
        string tenantId, Guid toolId, CancellationToken cancellationToken = default);

    Task<ToolDefinition?> FindLatestToolAsync(
        string tenantId, string name, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
        string tenantId, CancellationToken cancellationToken = default);

    Task AddToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default);

    Task SaveToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This tool repository does not support updates.");

    Task<EngagementToolAllowlist?> FindAllowlistAsync(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementToolAllowlist>> ListAllowlistAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task UpsertAllowlistAsync(
        EngagementToolAllowlist allowlist,
        CancellationToken cancellationToken = default);
}

public sealed record ToolExecutionResult(
    bool IsError,
    string Output,
    IReadOnlyList<string> EvidenceReferences,
    int? StatusCode = null);

public sealed record ToolExecutionEvidence(
    string TenantId,
    Guid EngagementId,
    Guid ToolId,
    string ToolName,
    int ToolVersion,
    string TargetHost,
    int TargetPort,
    bool IsError,
    string Output,
    string WorkerId = "unknown",
    string CorrelationId = "",
    string? RequestContent = null);

public interface IGovernedToolDispatcher
{
    Task<ToolDispatchResult> InvokeAsync(
        string tenantId,
        Guid engagementId,
        string toolName,
        JsonElement arguments,
        ActorContext actor,
        string correlationId,
        Guid? approvalId = null,
        CancellationToken cancellationToken = default);
}

public interface IToolExecutionSandbox
{
    Task<ToolExecutionResult> ExecuteAsync(
        ToolDefinition tool,
        JsonElement arguments,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Engagement-aware execution entry point. Adapters that need tenant/engagement/target
    /// context override this; MCP-style adapters keep the legacy behavior by default.
    /// </summary>
    Task<ToolExecutionResult> ExecuteAsync(
        ToolDefinition tool,
        JsonElement arguments,
        ToolExecutionContext context,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(tool, arguments, cancellationToken);
}

/// <summary>Trusted engagement context for one governed tool execution.</summary>
public sealed record ToolExecutionContext
{
    public ToolExecutionContext(
        string tenantId,
        Guid engagementId,
        string correlationId,
        string targetHost,
        int targetPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        if (engagementId == Guid.Empty)
        {
            throw new ArgumentException("A tool execution requires an engagement id.", nameof(engagementId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId, nameof(correlationId));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetHost, nameof(targetHost));
        ArgumentOutOfRangeException.ThrowIfLessThan(targetPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetPort, 65535);

        TenantId = tenantId.Trim();
        EngagementId = engagementId;
        CorrelationId = correlationId.Trim();
        TargetHost = targetHost.Trim();
        TargetPort = targetPort;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public string CorrelationId { get; }

    public string TargetHost { get; }

    public int TargetPort { get; }
}

public sealed record ToolEvidenceCaptureResult(
    string Reference,
    bool Complete,
    bool Truncated,
    bool Redacted,
    string Summary);

public interface IToolEvidenceCapture
{
    Task<ToolEvidenceCaptureResult> CaptureAsync(
        ToolExecutionEvidence evidence,
        CancellationToken cancellationToken = default);
}

public enum ToolDispatchOutcome
{
    Allowed,
    Denied,
    RequireApproval,
    Failed
}

public sealed record ToolDispatchResult(
    ToolDispatchOutcome Outcome,
    string Reason,
    string ToolName,
    int ToolVersion,
    ScopeDecision? ScopeDecision,
    ToolExecutionResult? Execution);