using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.Application.Tools;

/// <summary>
/// Human-only registration of MCP servers, versioned tools, and engagement allowlists. Model
/// output has no path into this service.
/// </summary>
public sealed class ToolRegistryService
{
    private readonly IToolRegistryRepository _repository;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public ToolRegistryService(
        IToolRegistryRepository repository,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<McpServerDefinition> RegisterServerAsync(
        string tenantId,
        string name,
        string endpoint,
        int version,
        bool enabled,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);
        var server = McpServerDefinition.Create(
            tenantId, name, endpoint, version, enabled, actor.Id, _clock.UtcNow);

        await AuditAsync(
            tenantId,
            null,
            actor,
            "tool.server.registered",
            $"MCP server '{server.Name}' v{server.Version} registered at {server.Endpoint}.",
            correlationId,
            cancellationToken).ConfigureAwait(false);
        await _repository.AddServerAsync(server, cancellationToken).ConfigureAwait(false);
        return server;
    }

    public async Task<ToolDefinition> RegisterToolAsync(
        string tenantId,
        string name,
        int version,
        string description,
        ActionClass actionClass,
        JsonElement parametersSchema,
        Guid mcpServerId,
        string remoteName,
        string targetHostArgument,
        string targetPortArgument,
        bool enabled,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);

        var server = await _repository
            .FindServerAsync(tenantId, mcpServerId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"MCP server '{mcpServerId}' was not found.");

        if (!server.IsEnabled)
        {
            throw new InvalidOperationException("Cannot register a tool on a disabled MCP server.");
        }

        var tool = ToolDefinition.Create(
            tenantId,
            name,
            version,
            description,
            actionClass,
            parametersSchema,
            mcpServerId,
            remoteName,
            targetHostArgument,
            targetPortArgument,
            enabled,
            actor.Id,
            _clock.UtcNow);

        await AuditAsync(
            tenantId,
            null,
            actor,
            "tool.registered",
            $"Tool '{tool.Name}' v{tool.Version} registered with class {tool.ActionClass}.",
            correlationId,
            cancellationToken).ConfigureAwait(false);
        await _repository.AddToolAsync(tool, cancellationToken).ConfigureAwait(false);
        return tool;
    }

    public async Task<EngagementToolAllowlist> AllowToolAsync(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        int toolVersion,
        bool enabled,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        EnsureHuman(actor);

        var tool = await _repository
            .FindToolAsync(tenantId, toolId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Tool '{toolId}' was not found.");

        if (tool.Version != toolVersion)
        {
            throw new InvalidOperationException("The allowlist must reference the exact approved tool version.");
        }

        var existing = await _repository
            .FindAllowlistAsync(tenantId, engagementId, toolId, cancellationToken)
            .ConfigureAwait(false);

        var allowlist = existing is null
            ? EngagementToolAllowlist.Create(
                tenantId, engagementId, toolId, toolVersion, enabled, actor.Id, _clock.UtcNow)
            : existing.SetEnabled(enabled);

        await AuditAsync(
            tenantId,
            engagementId,
            actor,
            "tool.allowlist.changed",
            $"Tool '{tool.Name}' v{tool.Version} allowlist set to {enabled}.",
            correlationId,
            cancellationToken).ConfigureAwait(false);
        await _repository.UpsertAllowlistAsync(allowlist, cancellationToken).ConfigureAwait(false);
        return allowlist;
    }

    public Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        _repository.ListServersAsync(tenantId, cancellationToken);

    public Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        _repository.ListToolsAsync(tenantId, cancellationToken);

    private static void EnsureHuman(ActorContext actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Category != AuditActorCategory.Human)
        {
            throw new ToolRegistrationAuthorizationException(
                "Only a human may register MCP servers, tools, or allowlists.");
        }
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        Guid? engagementId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId?.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = reason
            },
            cancellationToken);
}

public sealed class ToolRegistrationAuthorizationException(string message) : Exception(message);