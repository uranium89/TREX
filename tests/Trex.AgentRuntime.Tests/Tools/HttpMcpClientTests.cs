using System.Net;
using System.Text;
using System.Text.Json;

using Trex.Application.Tools;
using Trex.Domain.Tools;
using Trex.Infrastructure.Tools;

namespace Trex.AgentRuntime.Tests.Tools;

public sealed class HttpMcpClientTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task List_tools_parses_descriptors()
    {
        var handler = new StubHandler(_ => Json("""
            { "jsonrpc":"2.0", "id":"1", "result":{ "tools":[
              { "name":"http.get", "description":"Read", "inputSchema":{ "type":"object", "properties":{} } }
            ] } }
            """));
        var client = new HttpMcpClient(new HttpClient(handler));

        var tools = await client.ListToolsAsync(Server());

        var tool = Assert.Single(tools);
        Assert.Equal("http.get", tool.Name);
        Assert.Equal(JsonValueKind.Object, tool.InputSchema.ValueKind);
    }

    [Fact]
    public async Task Call_tool_sends_name_and_arguments_and_parses_content()
    {
        var handler = new StubHandler(_ => Json("""
            { "jsonrpc":"2.0", "id":"1", "result":{ "isError":false, "content":[ { "type":"text", "text":"ok" } ] } }
            """));
        var client = new HttpMcpClient(new HttpClient(handler));

        var result = await client.CallToolAsync(
            Server(), "http.get", JsonSerializer.SerializeToElement(new { host = "app.lab.example", port = 443 }));

        Assert.False(result.IsError);
        Assert.Contains("ok", result.Content, StringComparison.Ordinal);
        Assert.Contains("tools/call", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_rpc_error_is_a_transport_failure()
    {
        var handler = new StubHandler(_ => Json("""
            { "jsonrpc":"2.0", "id":"1", "error":{ "code":-32602, "message":"bad args" } }
            """));
        var client = new HttpMcpClient(new HttpClient(handler));

        var exception = await Assert.ThrowsAsync<McpTransportException>(
            () => client.ListToolsAsync(Server()));

        Assert.Contains("bad args", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Malformed_response_is_a_transport_failure()
    {
        var handler = new StubHandler(_ => Json("{ not json"));
        var client = new HttpMcpClient(new HttpClient(handler));

        await Assert.ThrowsAsync<McpTransportException>(() => client.ListToolsAsync(Server()));
    }

    [Fact]
    public async Task Http_failure_and_timeout_are_surfaced()
    {
        var http = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var client = new HttpMcpClient(new HttpClient(http));
        await Assert.ThrowsAsync<McpTransportException>(() => client.ListToolsAsync(Server()));

        var slow = new StubHandler(async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            return Json("{}");
        });
        var timeoutClient = new HttpMcpClient(new HttpClient(slow) { Timeout = TimeSpan.FromMilliseconds(50) });
        await Assert.ThrowsAsync<McpTransportException>(() => timeoutClient.ListToolsAsync(Server()));
    }

    [Fact]
    public async Task Cancellation_is_propagated()
    {
        var client = new HttpMcpClient(new HttpClient(new StubHandler(_ => Json("{}"))));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.ListToolsAsync(Server(), cancellation.Token));
    }

    private static McpServerDefinition Server() =>
        McpServerDefinition.Create(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, "human-1", Now);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public string Body { get; private set; } = string.Empty;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> syncHandler)
            : this(request => Task.FromResult(syncHandler(request)))
        {
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await handler(request);
        }
    }
}