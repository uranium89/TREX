using System.Text.Json;
using System.Text.RegularExpressions;

using Trex.Domain.Governance;

namespace Trex.Domain.Tools;

/// <summary>
/// Versioned, human-approved tool metadata. Parameters are a strict JSON Schema; the action
/// class is trusted metadata, never model-supplied. Model output cannot register tools.
/// </summary>
public sealed partial record ToolDefinition
{
    private ToolDefinition(
        Guid id,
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
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        Name = name;
        Version = version;
        Description = description;
        ActionClass = actionClass;
        ParametersSchema = parametersSchema;
        McpServerId = mcpServerId;
        RemoteName = remoteName;
        TargetHostArgument = targetHostArgument;
        TargetPortArgument = targetPortArgument;
        IsEnabled = isEnabled;
        Revision = revision;
        ApprovedBy = approvedBy;
        ApprovedAtUtc = approvedAtUtc;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public string Name { get; }

    public int Version { get; }

    public string Description { get; }

    public ActionClass ActionClass { get; }

    public JsonElement ParametersSchema { get; }

    public Guid McpServerId { get; }

    public string RemoteName { get; }

    public string TargetHostArgument { get; }

    public string TargetPortArgument { get; }

    public bool IsEnabled { get; private set; }

    public long Revision { get; private set; }

    public string ApprovedBy { get; }

    public DateTimeOffset ApprovedAtUtc { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public static ToolDefinition Create(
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
        bool isEnabled,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(description, nameof(description));
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteName, nameof(remoteName));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetHostArgument, nameof(targetHostArgument));
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPortArgument, nameof(targetPortArgument));
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBy, nameof(approvedBy));
        if (!ToolNameRegex().IsMatch(name))
        {
            throw new ArgumentException("Tool name must be a simple registry identifier.", nameof(name));
        }

        if (!RemoteNameRegex().IsMatch(remoteName))
        {
            throw new ArgumentException("Remote tool name is invalid.", nameof(remoteName));
        }

        if (description.Trim().Length > 1000)
        {
            throw new ArgumentException("Tool description is too long.", nameof(description));
        }

        if (mcpServerId == Guid.Empty)
        {
            throw new ArgumentException("A tool requires an MCP server id.", nameof(mcpServerId));
        }

        if (!Enum.IsDefined(actionClass))
        {
            throw new ArgumentException("Unknown action class.", nameof(actionClass));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        JsonSchemaValidator.EnsureValidSchema(parametersSchema);

        return new ToolDefinition(
            id ?? Guid.NewGuid(),
            tenantId.Trim(),
            name.Trim(),
            version,
            description.Trim(),
            actionClass,
            parametersSchema.Clone(),
            mcpServerId,
            remoteName.Trim(),
            targetHostArgument.Trim(),
            targetPortArgument.Trim(),
            isEnabled,
            0,
            approvedBy.Trim(),
            approvedAtUtc.ToUniversalTime(),
            approvedAtUtc.ToUniversalTime());
    }

    public static ToolDefinition Rehydrate(
        Guid id,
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
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        DateTimeOffset createdAtUtc) =>
        new(
            id,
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
            isEnabled,
            revision,
            approvedBy,
            approvedAtUtc.ToUniversalTime(),
            createdAtUtc.ToUniversalTime());

    public ToolDefinition SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        Revision++;
        return this;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex ToolNameRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex RemoteNameRegex();
}