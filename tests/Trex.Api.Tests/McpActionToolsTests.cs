using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Engagements;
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