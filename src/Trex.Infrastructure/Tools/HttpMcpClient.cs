using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Tools;
using Trex.Domain.Tools;

namespace Trex.Infrastructure.Tools;

/// <summary>
/// Minimal HTTP JSON-RPC MCP client for local/approved servers. It supports tools/list and
/// tools/call and surfaces transport, timeout, cancellation, and malformed-response failures.
/// </summary>
public sealed class HttpMcpClient(HttpClient httpClient) : IMcpClient
{
    private readonly HttpClient _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

    public async Task<IReadOnlyList<McpToolDescriptor>> ListToolsAsync(
        McpServerDefinition server,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var response = await SendAsync(
            server,
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = Guid.NewGuid().ToString("N"),
                ["method"] = "tools/list",
                ["params"] = new JsonObject()
            },
            cancellationToken).ConfigureAwait(false);

        if (!response.TryGetProperty("result", out var result)
            || !result.TryGetProperty("tools", out var tools)
            || tools.ValueKind != JsonValueKind.Array)
        {
            throw new McpTransportException("MCP tools/list response did not include a tools array.");
        }

        var descriptors = new List<McpToolDescriptor>();
        foreach (var tool in tools.EnumerateArray())
        {
            var name = tool.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
            var description = tool.TryGetProperty("description", out var descriptionElement)
                ? descriptionElement.GetString() ?? string.Empty
                : string.Empty;
            var schema = tool.TryGetProperty("inputSchema", out var schemaElement)
                ? schemaElement.Clone()
                : JsonSerializer.SerializeToElement(new { type = "object", properties = new { } });

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new McpTransportException("MCP tool descriptor is missing a name.");
            }

            descriptors.Add(new McpToolDescriptor(name, description, schema));
        }

        return descriptors;
    }

    public async Task<McpCallResult> CallToolAsync(
        McpServerDefinition server,
        string toolName,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new McpTransportException("MCP tool arguments must be a JSON object.");
        }

        var response = await SendAsync(
            server,
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = Guid.NewGuid().ToString("N"),
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = toolName,
                    ["arguments"] = JsonNode.Parse(arguments.GetRawText())
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (!response.TryGetProperty("result", out var result))
        {
            throw new McpTransportException("MCP tools/call response did not include a result.");
        }

        var isError = result.TryGetProperty("isError", out var errorElement)
            && errorElement.ValueKind == JsonValueKind.True;
        var content = new System.Text.StringBuilder();
        if (result.TryGetProperty("content", out var contentElement)
            && contentElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in contentElement.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var text)
                    && text.ValueKind == JsonValueKind.String)
                {
                    content.AppendLine(text.GetString());
                }
            }
        }

        return new McpCallResult(isError, content.ToString());
    }

    private async Task<JsonElement> SendAsync(
        McpServerDefinition server,
        JsonObject payload,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var response = await _http
                .PostAsJsonAsync(server.Endpoint, payload, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new McpTransportException(
                    $"MCP server returned HTTP {(int)response.StatusCode}.");
            }

            var json = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement.Clone();

            if (root.TryGetProperty("error", out var error))
            {
                var code = error.TryGetProperty("code", out var codeElement) ? codeElement.GetRawText() : "?";
                var message = error.TryGetProperty("message", out var messageElement)
                    ? messageElement.GetString()
                    : "unknown MCP error";
                throw new McpTransportException($"MCP JSON-RPC error {code}: {message}");
            }

            return root;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException exception)
        {
            throw new McpTransportException("MCP request timed out.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new McpTransportException("MCP transport failed.", exception);
        }
        catch (JsonException exception)
        {
            throw new McpTransportException("MCP response was malformed JSON.", exception);
        }
    }
}