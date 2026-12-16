using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Mcp;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Api.Tests;

/// <summary>Unit tests for the transport-agnostic MCP protocol dispatch (no HTTP, no database).</summary>
public sealed class McpProtocolTests
{
    private static McpRequestContext Context() => new(
        "default",
        new ActorContext("test-agent", AuditActorCategory.System),
        new HashSet<Capability>(),
        Guid.NewGuid().ToString("N"));

    private static JsonRpcRequest Request(string json) =>
        JsonSerializer.Deserialize<JsonRpcRequest>(json, McpJson.Options)!;

    [Fact]
    public async Task Initialize_returns_capabilities()
    {
        var service = Service();

        var response = await service.HandleAsync(
            Request("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Number, root.GetProperty("id").ValueKind);
        var result = root.GetProperty("result");
        Assert.Equal("2024-11-05", result.GetProperty("protocolVersion").GetString());
        Assert.False(result.GetProperty("capabilities")
            .GetProperty("tools").GetProperty("listChanged").GetBoolean());
        Assert.Equal("trex", result.GetProperty("serverInfo").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Tools_list_returns_empty_array()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":"a","method":"tools/list"}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        var tools = document.RootElement.GetProperty("result").GetProperty("tools");
        Assert.Equal(JsonValueKind.Array, tools.ValueKind);
        Assert.Equal(0, tools.GetArrayLength());
    }

    [Fact]
    public async Task Resources_list_returns_empty_array()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":2,"method":"resources/list"}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        var resources = document.RootElement.GetProperty("result").GetProperty("resources");
        Assert.Equal(0, resources.GetArrayLength());
    }

    [Fact]
    public async Task Ping_returns_empty_object()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":3,"method":"ping"}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task Unknown_method_returns_32601()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":4,"method":"bogus/method"}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        Assert.Equal(-32601, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Unknown_tool_returns_32602()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"nope","arguments":{}}}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        Assert.Equal(-32602, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Notification_returns_null()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""),
            Context());

        Assert.Null(response);
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"ping"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"tools/list"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"bogus/method"}""")]
    public async Task Id_less_requests_are_notifications_and_get_no_response(string json)
    {
        var response = await Service().HandleAsync(Request(json), Context());

        Assert.Null(response);
    }

    [Fact]
    public async Task Successful_tool_calls_are_audited_with_tool_name_outcome_and_key()
    {
        var auditLog = new CapturingAuditLog();
        var clock = new FixedClock();
        var service = new McpServerService(
            new RecordingToolSet(), new EmptyMcpResourceSet(), new AuditService(auditLog, clock), clock);

        await service.HandleAsync(
            Request("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"trex.ping","arguments":{}}}"""),
            Context());

        var entry = Assert.Single(auditLog.Entries);
        Assert.Equal("mcp.tools.call", entry.Action);
        Assert.Equal(AuditOutcome.Allowed, entry.Outcome);
        Assert.Contains("trex.ping", entry.Reason);
    }

    [Fact]
    public async Task Denied_tool_calls_are_audited()
    {
        var auditLog = new CapturingAuditLog();
        var clock = new FixedClock();
        var service = new McpServerService(
            new RecordingToolSet(), new EmptyMcpResourceSet(), new AuditService(auditLog, clock), clock);

        await service.HandleAsync(
            Request("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"trex.nope","arguments":{}}}"""),
            Context());

        var entry = Assert.Single(auditLog.Entries);
        Assert.Equal(AuditOutcome.Denied, entry.Outcome);
        Assert.Contains("trex.nope", entry.Reason);
    }

    private sealed class RecordingToolSet : IMcpToolSet
    {
        public Task<IReadOnlyList<McpServerToolDescriptor>> ListToolsAsync(
            McpRequestContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpServerToolDescriptor>>([]);

        public Task<CallToolResult> CallAsync(
            McpRequestContext context,
            string name,
            JsonElement arguments,
            CancellationToken cancellationToken = default) =>
            name == "trex.ping"
                ? Task.FromResult(new CallToolResult([new McpContent("text", "pong")], false))
                : throw new McpToolNotFoundException(name);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId,
                Entries.Count,
                draft.EngagementId,
                draft.ActorId,
                draft.ActorCategory,
                draft.Action,
                draft.OccurredAtUtc,
                draft.CorrelationId,
                draft.Outcome,
                draft.Reason,
                AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }

    [Fact]
    public async Task Missing_method_returns_32600()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"2.0","id":6}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        Assert.Equal(-32600, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Wrong_jsonrpc_version_returns_32600()
    {
        var response = await Service().HandleAsync(
            Request("""{"jsonrpc":"1.0","id":7,"method":"ping"}"""),
            Context());

        using var document = JsonDocument.Parse(response!);
        Assert.Equal(-32600, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    private static McpServerService Service() => new(new EmptyMcpToolSet(), new EmptyMcpResourceSet());
}

/// <summary>HTTP-level checks for the <c>/mcp</c> endpoint.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class McpEndpointTests(ApiFactory factory)
{
    [Fact]
    public async Task Endpoint_rejects_unauthenticated_with_32001()
    {
        var client = factory.CreateClient();

        var response = await PostRpcAsync(
            client,
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-32001, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Endpoint_rejects_malformed_json_with_32700()
    {
        var client = factory.CreateClient();
        var key = await CreateKeyAsync();

        var response = await PostRpcAsync(client, "{ not json", key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-32700, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Endpoint_rejects_oversized_body_with_32600()
    {
        var client = factory.CreateClient();
        var key = await CreateKeyAsync();

        var response = await PostRpcAsync(client, new string('x', 1_200_000), key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-32600, ErrorCode(await response.Content.ReadAsStringAsync()));
    }

    private async Task<string> CreateKeyAsync()
    {
        var tenant = $"tenant-{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        var created = await scope.ServiceProvider
            .GetRequiredService<ApiKeyService>()
            .CreateAsync(
                tenant,
                "mcp-endpoint-test",
                new HashSet<Capability> { Capability.ReadEvidence },
                null,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));
        return created.PlaintextKey;
    }

    private static async Task<HttpResponseMessage> PostRpcAsync(
        HttpClient client,
        string json,
        string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return await client.SendAsync(request);
    }

    private static int ErrorCode(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("error").GetProperty("code").GetInt32();
    }
}