using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trex.Api.Mcp;

internal static class McpErrorResponses
{
    public static IResult JsonRpcError(JsonElement? id, int code, string message)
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
}