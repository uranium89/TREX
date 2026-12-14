using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Trex.Application.Engagements;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Application.Mcp;
using Trex.Application.Mcp.Tools;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Scope;

namespace Trex.Api.Tests;

/// <summary>Unit tests for <c>trex.run_tool</c> delegation and outcome mapping (no HTTP, no database).</summary>
public sealed class RunToolToolTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Allowed_outcome_returns_output_and_evidence()
    {
        var dispatcher = new FakeDispatcher(new ToolDispatchResult(
            ToolDispatchOutcome.Allowed,
            "Tool executed.",
            "http.get",
            1,
            null,
            new ToolExecutionResult(false, "banner text", ["ref-1"])));
        var tool = new RunToolTool(dispatcher);

        var result = await tool.InvokeAsync(Context(), Arguments());

        Assert.False(result.IsError);
        Assert.Equal("http.get", dispatcher.LastCall!.Value.ToolName);
        Assert.Contains("allowed", result.Content[0].Text);
        Assert.Contains("banner text", result.Content[0].Text);
    }

    [Fact]
    public async Task Denied_outcome_is_an_error()
    {
        var dispatcher = new FakeDispatcher(new ToolDispatchResult(
            ToolDispatchOutcome.Denied, "Out of scope.", "http.get", 1, null, null));
        var tool = new RunToolTool(dispatcher);

        var result = await tool.InvokeAsync(Context(), Arguments());

        Assert.True(result.IsError);
        Assert.Contains("Denied: Out of scope.", result.Content[0].Text);
    }

    [Fact]
    public async Task Require_approval_outcome_is_an_error()
    {
        var dispatcher = new FakeDispatcher(new ToolDispatchResult(
            ToolDispatchOutcome.RequireApproval, "Needs human approval.", "http.get", 1, null, null));
        var tool = new RunToolTool(dispatcher);

        var result = await tool.InvokeAsync(Context(), Arguments());

        Assert.True(result.IsError);
        Assert.Contains("Approval required: Needs human approval.", result.Content[0].Text);
    }

    [Fact]
    public async Task Missing_capability_is_denied_without_invoking_dispatcher()
    {
        var dispatcher = new FakeDispatcher(new ToolDispatchResult(
            ToolDispatchOutcome.Allowed, "should not run", "http.get", 1, null, null));
        var tool = new RunToolTool(dispatcher);
        var context = new McpRequestContext(
            "tenant-a",
            new ActorContext("svc-1", AuditActorCategory.ServiceAccount),
            new HashSet<Capability>(),
            "corr");

        var result = await tool.InvokeAsync(context, Arguments());

        Assert.True(result.IsError);
        Assert.Equal("Not authorized.", result.Content[0].Text);
        Assert.Null(dispatcher.LastCall);
    }

    private static McpRequestContext Context() => new(
        "tenant-a",
        new ActorContext("svc-1", AuditActorCategory.ServiceAccount),
        new HashSet<Capability> { Capability.RunEngagement },
        "corr");

    private static JsonElement Arguments() => JsonSerializer.SerializeToElement(
        new { engagementId = Guid.NewGuid().ToString("D"), toolName = "http.get" },
        JsonOptions);

    private sealed class FakeDispatcher(ToolDispatchResult result) : IGovernedToolDispatcher
    {
        public (string TenantId, Guid EngagementId, string ToolName)? LastCall { get; private set; }

        public Task<ToolDispatchResult> InvokeAsync(
            string tenantId,
            Guid engagementId,
            string toolName,
            JsonElement arguments,
            ActorContext actor,
            string correlationId,
            Guid? approvalId = null,
            CancellationToken cancellationToken = default)
        {
            LastCall = (tenantId, engagementId, toolName);
            return Task.FromResult(result);
        }
    }
}

/// <summary>Integration checks for <c>trex.transition_engagement</c>.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class McpTransitionToolTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Abort_transition_succeeds_for_a_draft_engagement()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Draft Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.RunEngagement });

        var result = await CallToolAsync(
            client,
            "trex.transition_engagement",
            new { engagementId = engagementId.ToString("D"), transition = "abort" });

        Assert.False(result.IsError);
        Assert.Contains("Aborted", result.Text);
    }

    [Fact]
    public async Task Illegal_transition_is_rejected()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Draft Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.RunEngagement });

        var result = await CallToolAsync(
            client,
            "trex.transition_engagement",
            new { engagementId = engagementId.ToString("D"), transition = "pause" });

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task Missing_capability_is_denied()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Draft Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var result = await CallToolAsync(
            client,
            "trex.transition_engagement",
            new { engagementId = engagementId.ToString("D"), transition = "abort" });

        Assert.True(result.IsError);
        Assert.Equal("Not authorized.", result.Text);
    }

    private async Task<Guid> SeedEngagementAsync(string tenant, string name)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        var engagement = await scope.ServiceProvider
            .GetRequiredService<EngagementService>()
            .CreateAsync(
                tenant,
                name,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));
        return engagement.Id;
    }

    private async Task<HttpClient> McpClientAsync(string tenant, IReadOnlySet<Capability> capabilities)
    {
        using var scope = factory.Services.CreateScope();
        var created = await scope.ServiceProvider
            .GetRequiredService<ApiKeyService>()
            .CreateAsync(
                tenant,
                "mcp-action-test",
                capabilities,
                null,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", created.PlaintextKey);
        return client;
    }

    private static async Task<CallOutcome> CallToolAsync(
        HttpClient client,
        string name,
        object arguments)
    {
        var response = await client.PostAsJsonAsync(
            "/mcp",
            new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name, arguments } },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var result = document.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var isErrorElement)
            && isErrorElement.GetBoolean();
        var content = result.GetProperty("content");
        var text = content.GetArrayLength() > 0
            ? content[0].GetProperty("text").GetString() ?? string.Empty
            : string.Empty;
        return new CallOutcome(isError, text);
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private sealed record CallOutcome(bool IsError, string Text);
}
/// <summary>
/// Integration checks that <c>trex.run_tool</c> ingests allowed <c>web.*</c> output through the
/// real <c>WebAssessmentResultIngestor</c> and leaves denied, approval-gated, and non-web results
/// untouched. The governed dispatcher is replaced so the test isolates the MCP ingestion wiring
/// from the sandbox, while scope evaluation, persistence, and redaction stay real.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class RunToolIngestionTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Allowed_web_output_is_ingested_once_and_other_outcomes_are_not()
    {
        var dispatcher = new QueuedDispatcher();
        using var custom = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IGovernedToolDispatcher>();
                services.AddSingleton<IGovernedToolDispatcher>(dispatcher);
            }));

        var tenant = NewTenant();
        using var creator = Client(custom, "operator-1", tenant);
        using var reviewer = Client(custom, "reviewer-1", tenant);
        const int port = 8099;
        var setup = await CreateFromUrlAsync(creator, $"http://127.0.0.1:{port}/");
        await ApproveEngagementAndRoeAsync(creator, reviewer, setup);

        using var mcp = await McpClientAsync(
            custom, tenant, new HashSet<Capability> { Capability.RunEngagement });
        var engagementId = setup.Engagement.Id.ToString("D");

        dispatcher.Enqueue(new ToolDispatchResult(
            ToolDispatchOutcome.Allowed,
            "Tool executed.",
            "web.http_inspect",
            1,
            null,
            new ToolExecutionResult(false, WebPayload(port), [Guid.NewGuid().ToString("D")])));
        var allowed = await CallToolAsync(
            mcp, "trex.run_tool", new { engagementId, toolName = "web.http_inspect" });
        Assert.False(allowed.IsError);
        Assert.Contains("\"ingestSummary\":", allowed.Text);
        Assert.Contains("\"flowsPersisted\":1", allowed.Text);

        dispatcher.Enqueue(new ToolDispatchResult(
            ToolDispatchOutcome.Denied, "Out of scope.", "web.http_inspect", 1, null, null));
        var denied = await CallToolAsync(
            mcp, "trex.run_tool", new { engagementId, toolName = "web.http_inspect" });
        Assert.True(denied.IsError);
        Assert.Contains("Denied: Out of scope.", denied.Text);

        dispatcher.Enqueue(new ToolDispatchResult(
            ToolDispatchOutcome.RequireApproval, "Needs human approval.", "web.http_inspect", 1, null, null));
        var approval = await CallToolAsync(
            mcp, "trex.run_tool", new { engagementId, toolName = "web.http_inspect" });
        Assert.True(approval.IsError);
        Assert.Contains("Approval required: Needs human approval.", approval.Text);

        dispatcher.Enqueue(new ToolDispatchResult(
            ToolDispatchOutcome.Allowed,
            "Tool executed.",
            "http.get",
            1,
            null,
            new ToolExecutionResult(false, "banner", [])));
        var nonWeb = await CallToolAsync(
            mcp, "trex.run_tool", new { engagementId, toolName = "http.get" });
        Assert.False(nonWeb.IsError);
        Assert.DoesNotContain("ingestSummary", nonWeb.Text);

        var traffic = await creator.GetFromJsonAsync<JsonElement>(
            $"/api/traffic?engagementId={setup.Engagement.Id:D}", JsonOptions);
        Assert.Equal(1, traffic.GetProperty("total").GetInt32());
        var flow = Assert.Single(traffic.GetProperty("items").EnumerateArray());
        Assert.Equal("127.0.0.1", flow.GetProperty("host").GetString());
        Assert.DoesNotContain(
            "secret-token",
            flow.GetProperty("redactedRequestHeaders").GetString(),
            StringComparison.Ordinal);
    }

    private static string WebPayload(int port) => $$"""
        {
          "flows": [
            {
              "method": "GET",
              "url": "http://127.0.0.1:{{port}}/",
              "host": "127.0.0.1",
              "port": {{port}},
              "statusCode": 200,
              "contentType": "text/html",
              "responseSizeBytes": 120,
              "requestHeaders": { "Authorization": "Bearer secret-token" },
              "responseHeaders": { "Set-Cookie": "session=secret-cookie" },
              "responseBodyExcerpt": "<html>ok</html>"
            }
          ],
          "observations": [],
          "candidateFindings": [],
          "discoveredEndpoints": []
        }
        """;

    private static async Task<UrlEngagementSetupResponse> CreateFromUrlAsync(
        HttpClient client,
        string targetUrl)
    {
        var now = DateTimeOffset.UtcNow;
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            new CreateUrlEngagementRequest(
                targetUrl,
                null,
                "Example Customer Security",
                new string('d', 64),
                "signature-id=m17",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC"),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;
    }

    private static async Task ApproveEngagementAndRoeAsync(
        HttpClient creator,
        HttpClient reviewer,
        UrlEngagementSetupResponse setup)
    {
        var id = setup.Engagement.Id;
        await EnsureSuccessAsync(await creator.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/submit", new { }, JsonOptions));
        await EnsureSuccessAsync(await reviewer.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/approve", new { }, JsonOptions));
        await EnsureSuccessAsync(await reviewer.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/roe/{setup.DraftRoe.Version}/approve", new { }, JsonOptions));
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        Assert.True(
            response.IsSuccessStatusCode,
            $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task<HttpClient> McpClientAsync(
        WebApplicationFactory<Program> custom,
        string tenant,
        IReadOnlySet<Capability> capabilities)
    {
        using var scope = custom.Services.CreateScope();
        var created = await scope.ServiceProvider
            .GetRequiredService<ApiKeyService>()
            .CreateAsync(
                tenant,
                "mcp-ingest-test",
                capabilities,
                null,
                new ActorContext("admin", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));

        var client = custom.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", created.PlaintextKey);
        return client;
    }

    private static HttpClient Client(
        WebApplicationFactory<Program> custom,
        string actor,
        string tenant)
    {
        var client = custom.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actor);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenant);
        return client;
    }

    private static async Task<CallOutcome> CallToolAsync(
        HttpClient client,
        string name,
        object arguments)
    {
        var response = await client.PostAsJsonAsync(
            "/mcp",
            new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name, arguments } },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var result = document.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var isErrorElement)
            && isErrorElement.GetBoolean();
        var content = result.GetProperty("content");
        var text = content.GetArrayLength() > 0
            ? content[0].GetProperty("text").GetString() ?? string.Empty
            : string.Empty;
        return new CallOutcome(isError, text);
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private sealed record CallOutcome(bool IsError, string Text);

    private sealed class QueuedDispatcher : IGovernedToolDispatcher
    {
        private readonly Queue<ToolDispatchResult> _results = new();

        public void Enqueue(ToolDispatchResult result) => _results.Enqueue(result);

        public Task<ToolDispatchResult> InvokeAsync(
            string tenantId,
            Guid engagementId,
            string toolName,
            JsonElement arguments,
            ActorContext actor,
            string correlationId,
            Guid? approvalId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_results.Dequeue());
    }
}