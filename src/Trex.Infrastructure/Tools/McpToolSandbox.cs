using System.Text.Json;

using Trex.Application.Tools;
using Trex.Domain.Tools;

namespace Trex.Infrastructure.Tools;

/// <summary>
/// Local/MCP-backed tool execution adapter. The tool's registered MCP server and remote name
/// are trusted registry data; the caller has already passed governance checks.
/// </summary>
public sealed class McpToolSandbox(
    IToolRegistryRepository repository,
    IMcpClient mcpClient) : IToolExecutionSandbox
{
    public async Task<ToolExecutionResult> ExecuteAsync(
        ToolDefinition tool,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tool);

        var server = await repository
            .FindServerAsync(tool.TenantId, tool.McpServerId, cancellationToken)
            .ConfigureAwait(false);

        if (server is null || !server.IsEnabled)
        {
            throw new InvalidOperationException("The tool's MCP server is unavailable or disabled.");
        }

        var result = await mcpClient
            .CallToolAsync(server, tool.RemoteName, arguments, cancellationToken)
            .ConfigureAwait(false);

        return new ToolExecutionResult(result.IsError, result.Content, []);
    }
}