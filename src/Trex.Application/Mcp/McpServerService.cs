using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Audit;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Mcp;

/// <summary>
/// Transport-agnostic MCP server dispatch. Maps JSON-RPC 2.0 methods to tool/resource ports and
/// returns a JSON-RPC response string (or <c>null</c> for notifications). It never reads HTTP
/// state and never leaks internal exception details.
/// </summary>
public sealed class McpServerService
{
    private const string ProtocolVersion = "2024-11-05";

    private readonly IMcpToolSet _tools;
    private readonly IMcpResourceSet _resources;
    private readonly AuditService? _audit;
    private readonly IClock? _clock;

    public McpServerService(
        IMcpToolSet tools,
        IMcpResourceSet resources,
        AuditService? audit = null,
        IClock? clock = null)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _audit = audit;
        _clock = clock;
    }

    public async Task<string?> HandleAsync(
        JsonRpcRequest request,
        McpRequestContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        if (!string.Equals(request.JsonRpc, "2.0", StringComparison.Ordinal))
        {
            return Envelope(request.Id, error: (-32600, "Invalid Request: jsonrpc must be \"2.0\"."));
        }

        if (string.IsNullOrWhiteSpace(request.Method))
        {
            return Envelope(request.Id, error: (-32600, "Invalid Request: method is required."));
        }

        if (request.Method == "notifications/initialized")
        {
            return null;
        }

        // JSON-RPC notifications (no id) are processed but never answered.
        var notification = request.Id is null;
        try
        {
            object result = request.Method switch
            {
                "initialize" => BuildInitialize(request),
                "ping" => new { },
                "tools/list" => await HandleListToolsAsync(context, cancellationToken).ConfigureAwait(false),
                "tools/call" => await HandleCallToolAsync(request, context, cancellationToken).ConfigureAwait(false),
                "resources/list" => await HandleListResourcesAsync(context, cancellationToken).ConfigureAwait(false),
                "resources/read" => await HandleReadResourceAsync(request, context, cancellationToken).ConfigureAwait(false),
                _ => throw new McpMethodNotFoundException(request.Method),
            };

            return notification ? null : Envelope(request.Id, result: result);
        }
        catch (McpMethodNotFoundException exception)
        {
            return notification ? null : Envelope(request.Id, error: (-32601, exception.Message));
        }
        catch (McpToolNotFoundException exception)
        {
            return notification ? null : Envelope(request.Id, error: (-32602, exception.Message));
        }
        catch (McpResourceNotFoundException exception)
        {
            return notification ? null : Envelope(request.Id, error: (-32602, exception.Message));
        }
        catch (McpInvalidParamsException exception)
        {
            return notification ? null : Envelope(request.Id, error: (-32602, exception.Message));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return notification ? null : Envelope(request.Id, error: (-32603, "Internal error."));
        }
    }

    private static InitializeResult BuildInitialize(JsonRpcRequest request)
    {
        var protocolVersion = ProtocolVersion;
        if (request.Params is { ValueKind: JsonValueKind.Object } parameters
            && parameters.TryGetProperty("protocolVersion", out var version)
            && version.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(version.GetString()))
        {
            protocolVersion = version.GetString()!;
        }

        return new InitializeResult(
            protocolVersion,
            new ServerCapabilities(
                new McpToolsCapability(false),
                new McpResourcesCapability(false)),
            new ServerInfo("trex", "0.1.0"));
    }

    private async Task<ListToolsResult> HandleListToolsAsync(
        McpRequestContext context,
        CancellationToken cancellationToken)
    {
        var tools = await _tools.ListToolsAsync(context, cancellationToken).ConfigureAwait(false);
        return new ListToolsResult(tools);
    }

    private async Task<CallToolResult> HandleCallToolAsync(
        JsonRpcRequest request,
        McpRequestContext context,
        CancellationToken cancellationToken)
    {
        if (request.Params is not { ValueKind: JsonValueKind.Object })
        {
            throw new McpInvalidParamsException("tools/call params must be an object.");
        }

        if (!request.Params.Value.TryGetProperty("name", out var name)
            || name.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(name.GetString()))
        {
            throw new McpInvalidParamsException("tools/call requires a string name.");
        }

        var arguments = request.Params.Value.TryGetProperty("arguments", out var args)
            && args.ValueKind == JsonValueKind.Object
                ? args.Clone()
                : JsonSerializer.SerializeToElement(new { });

        var toolName = name.GetString()!;
        try
        {
            var result = await _tools
                .CallAsync(context, toolName, arguments, cancellationToken)
                .ConfigureAwait(false);
            await AuditToolCallAsync(context, toolName, AuditOutcome.Allowed, cancellationToken)
                .ConfigureAwait(false);
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await AuditToolCallAsync(context, toolName, AuditOutcome.Denied, cancellationToken)
                .ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Records every MCP tool call, including capability denials, with the tool name, outcome
    /// and the agent key that made it.
    /// </summary>
    private async Task AuditToolCallAsync(
        McpRequestContext context,
        string toolName,
        AuditOutcome outcome,
        CancellationToken cancellationToken)
    {
        if (_audit is null || _clock is null)
        {
            return;
        }

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = context.TenantId,
                ActorId = context.Actor.Id,
                ActorCategory = context.Actor.Category,
                Action = "mcp.tools.call",
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = context.CorrelationId,
                Outcome = outcome,
                Reason = outcome == AuditOutcome.Allowed
                    ? $"Tool '{toolName}' completed for agent key {context.Actor.Id}."
                    : $"Tool '{toolName}' was denied or failed for agent key {context.Actor.Id}."
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<ListResourcesResult> HandleListResourcesAsync(
        McpRequestContext context,
        CancellationToken cancellationToken)
    {
        var resources = await _resources.ListAsync(context, cancellationToken).ConfigureAwait(false);
        return new ListResourcesResult(resources);
    }

    private async Task<ReadResourceResult> HandleReadResourceAsync(
        JsonRpcRequest request,
        McpRequestContext context,
        CancellationToken cancellationToken)
    {
        if (request.Params is not { ValueKind: JsonValueKind.Object }
            || !request.Params.Value.TryGetProperty("uri", out var uri)
            || uri.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(uri.GetString()))
        {
            throw new McpInvalidParamsException("resources/read requires a string uri.");
        }

        return await _resources
            .ReadAsync(context, uri.GetString()!, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string Envelope(
        JsonElement? id,
        object? result = null,
        (int Code, string Message)? error = null)
    {
        var node = new JsonObject { ["jsonrpc"] = "2.0" };
        node["id"] = id is { } idElement ? JsonNode.Parse(idElement.GetRawText()) : null;

        if (error is { } err)
        {
            node["error"] = new JsonObject
            {
                ["code"] = err.Code,
                ["message"] = err.Message
            };
        }
        else
        {
            node["result"] = result is null
                ? new JsonObject()
                : JsonSerializer.SerializeToNode(result, McpJson.Options);
        }

        return node.ToJsonString();
    }
}