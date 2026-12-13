using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Trex.Application.Mcp;

namespace Trex.Api.Mcp;

/// <summary>
/// HTTP (Streamable HTTP) boundary for the MCP server. Reads a JSON-RPC 2.0 request, delegates
/// to the transport-agnostic <see cref="McpServerService"/>, and writes the JSON-RPC response.
/// Authentication is wired in a follow-up issue; until then every request is rejected as
/// unauthenticated.
/// </summary>
public static class McpEndpoints
{
    public const string CallerItemKey = "trex.mcp.caller";

    public static void MapMcpEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost("/mcp", HandleAsync);
    }

    private static async Task<IResult> HandleAsync(
        HttpContext http,
        McpServerService server,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var maxBytes = configuration.GetValue("Mcp:MaxRequestBytes", 1_048_576);

        var (json, tooLarge) = await ReadBodyAsync(http.Request, maxBytes, cancellationToken)
            .ConfigureAwait(false);
        if (tooLarge)
        {
            return JsonRpcError(null, -32600, "Request body too large.");
        }

        JsonRpcRequest request;
        try
        {
            request = JsonSerializer.Deserialize<JsonRpcRequest>(json, McpJson.Options)
                ?? throw new JsonException("Empty request body.");
        }
        catch (JsonException)
        {
            return JsonRpcError(null, -32700, "Parse error.");
        }

        if (http.Items[CallerItemKey] is not McpRequestContext context)
        {
            return JsonRpcError(request.Id, -32001, "Not authenticated.");
        }

        var body = await server.HandleAsync(request, context, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Results.StatusCode(StatusCodes.Status202Accepted);
        }

        return Results.Content(body, "application/json", Encoding.UTF8);
    }

    private static IResult JsonRpcError(JsonElement? id, int code, string message)
    {
        var node = new JsonObject { ["jsonrpc"] = "2.0" };
        node["id"] = id is { } idElement ? JsonNode.Parse(idElement.GetRawText()) : null;
        node["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        };

        return Results.Content(node.ToJsonString(), "application/json", Encoding.UTF8);
    }

    private static async Task<(string Json, bool TooLarge)> ReadBodyAsync(
        HttpRequest request,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is long length && length > maxBytes)
        {
            return (string.Empty, true);
        }

        await using var body = request.Body;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes)
            {
                return (string.Empty, true);
            }
        }

        return (Encoding.UTF8.GetString(buffer.ToArray()), false);
    }
}