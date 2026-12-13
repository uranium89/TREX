using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Audit;
using Trex.Domain.Tools;

namespace Trex.Application.Mcp;

/// <summary>
/// JSON-RPC 2.0 request envelope. <paramref name="Id"/> is preserved as a <see cref="JsonElement"/>
/// so string and number ids round-trip exactly; a null id indicates a notification.
/// </summary>
public sealed record JsonRpcRequest(
    [property: JsonPropertyName("jsonrpc")] string? JsonRpc,
    JsonElement? Id,
    string? Method,
    JsonElement? Params);

/// <summary>MCP server identity and capabilities returned by <c>initialize</c>.</summary>
public sealed record ServerInfo(string Name, string Version);

public sealed record McpToolsCapability(bool ListChanged);

public sealed record McpResourcesCapability(bool ListChanged);

public sealed record ServerCapabilities(McpToolsCapability? Tools, McpResourcesCapability? Resources);

public sealed record InitializeResult(
    string ProtocolVersion,
    ServerCapabilities Capabilities,
    ServerInfo ServerInfo);

/// <summary>A tool descriptor returned by <c>tools/list</c>.</summary>
public sealed record McpServerToolDescriptor(string Name, string Description, JsonElement InputSchema);

public sealed record ListToolsResult(IReadOnlyList<McpServerToolDescriptor> Tools);

public sealed record McpContent(string Type, string Text);

public sealed record CallToolResult(IReadOnlyList<McpContent> Content, bool IsError);

public sealed record McpResourceDescriptor(string Uri, string Name, string Description, string MimeType);

public sealed record ListResourcesResult(IReadOnlyList<McpResourceDescriptor> Resources);

public sealed record McpResourceContent(string Uri, string MimeType, string Text);

public sealed record ReadResourceResult(IReadOnlyList<McpResourceContent> Contents);

/// <summary>
/// The authenticated caller context for a single MCP request. Carries the tenant, the actor
/// (attributed in audit), and the capability set used for tool/resource authorization.
/// </summary>
public sealed record McpRequestContext(
    string TenantId,
    ActorContext Actor,
    IReadOnlySet<Capability> Capabilities,
    string CorrelationId)
{
    public static McpRequestContext ForServiceAccount(
        string tenantId,
        Guid subjectId,
        IReadOnlySet<Capability> capabilities,
        string correlationId) =>
        new(
            tenantId,
            new ActorContext(subjectId.ToString("D"), AuditActorCategory.ServiceAccount),
            capabilities,
            correlationId);
}

/// <summary>Transport-agnostic port for the tools an MCP server exposes.</summary>
public interface IMcpToolSet
{
    Task<IReadOnlyList<McpServerToolDescriptor>> ListToolsAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default);

    Task<CallToolResult> CallAsync(
        McpRequestContext context,
        string name,
        JsonElement arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>A single MCP tool. Each tool enforces its own capability and tenant scoping.</summary>
public interface IMcpTool
{
    string Name { get; }

    string Description { get; }

    JsonElement InputSchema { get; }

    Task<CallToolResult> InvokeAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>Aggregates registered <see cref="IMcpTool"/> handlers into an <see cref="IMcpToolSet"/>.</summary>
public sealed class McpToolSet(IEnumerable<IMcpTool> tools) : IMcpToolSet
{
    private readonly IReadOnlyDictionary<string, IMcpTool> _tools =
        tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);

    public Task<IReadOnlyList<McpServerToolDescriptor>> ListToolsAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<McpServerToolDescriptor>>(
            _tools.Values
                .OrderBy(tool => tool.Name, StringComparer.Ordinal)
                .Select(tool => new McpServerToolDescriptor(tool.Name, tool.Description, tool.InputSchema))
                .ToArray());

    public async Task<CallToolResult> CallAsync(
        McpRequestContext context,
        string name,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (!_tools.TryGetValue(name, out var tool))
        {
            throw new McpToolNotFoundException(name);
        }

        try
        {
            JsonSchemaValidator.ValidateArguments(tool.InputSchema, arguments);
        }
        catch (ToolSchemaException exception)
        {
            return McpResult.Error(exception.Message);
        }

        return await tool.InvokeAsync(context, arguments, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Builds <see cref="CallToolResult"/> values from tool output.</summary>
public static class McpResult
{
    public static CallToolResult Ok(object? value) => new(
        [new McpContent("text", JsonSerializer.Serialize(value, McpJson.Options))],
        false);

    public static CallToolResult Error(string message) => new(
        [new McpContent("text", message)],
        true);
}

/// <summary>Transport-agnostic port for the resources an MCP server exposes.</summary>
public interface IMcpResourceSet
{
    Task<IReadOnlyList<McpResourceDescriptor>> ListAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default);

    Task<ReadResourceResult> ReadAsync(
        McpRequestContext context,
        string uri,
        CancellationToken cancellationToken = default);
}

/// <summary>Empty tool set used before governed tools are registered (see M10 follow-ups).</summary>
public sealed class EmptyMcpToolSet : IMcpToolSet
{
    public Task<IReadOnlyList<McpServerToolDescriptor>> ListToolsAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<McpServerToolDescriptor>>([]);

    public Task<CallToolResult> CallAsync(
        McpRequestContext context,
        string name,
        JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        throw new McpToolNotFoundException(name);
}

/// <summary>Empty resource set used before governed resources are registered.</summary>
public sealed class EmptyMcpResourceSet : IMcpResourceSet
{
    public Task<IReadOnlyList<McpResourceDescriptor>> ListAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<McpResourceDescriptor>>([]);

    public Task<ReadResourceResult> ReadAsync(
        McpRequestContext context,
        string uri,
        CancellationToken cancellationToken = default) =>
        throw new McpResourceNotFoundException(uri);
}

public sealed class McpMethodNotFoundException(string method) : Exception($"Unknown method: {method}");

public sealed class McpToolNotFoundException(string name) : Exception($"Unknown tool: {name}");

public sealed class McpResourceNotFoundException(string uri) : Exception($"Unknown resource: {uri}");

public sealed class McpInvalidParamsException(string message) : Exception(message);

/// <summary>Shared JSON-RPC/MCP serialization options (camelCase, case-insensitive, string enums).</summary>
public static class McpJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}