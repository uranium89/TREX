using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Domain.Audit;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class McpReadToolsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task List_and_get_engagement_return_tenant_scoped_data()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Recon Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence, Capability.ViewAudit });

        var list = await CallToolAsync(client, "trex.list_engagements", new { });
        Assert.False(list.IsError);
        Assert.Contains(engagementId.ToString("D"), list.Text);
        Assert.Contains("Recon Engagement", list.Text);

        var detail = await CallToolAsync(
            client, "trex.get_engagement", new { engagementId = engagementId.ToString("D") });
        Assert.False(detail.IsError);
        Assert.Contains(engagementId.ToString("D"), detail.Text);
    }

    [Fact]
    public async Task Get_engagement_never_exposes_roe_hashes_or_credentials()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Recon Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var detail = await CallToolAsync(
            client, "trex.get_engagement", new { engagementId = engagementId.ToString("D") });

        Assert.False(detail.IsError);
        Assert.DoesNotContain("DocumentHash", detail.Text);
        Assert.DoesNotContain("SignatureMetadata", detail.Text);
        Assert.DoesNotContain("credential", detail.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Audit_requires_view_audit_capability()
    {
        var tenant = NewTenant();
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var audit = await CallToolAsync(client, "trex.list_audit", new { });

        Assert.True(audit.IsError);
        Assert.Equal("Not authorized.", audit.Text);
    }

    [Fact]
    public async Task Read_tools_deny_without_read_evidence()
    {
        var tenant = NewTenant();
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.RunEngagement });

        var list = await CallToolAsync(client, "trex.list_engagements", new { });

        Assert.True(list.IsError);
        Assert.Equal("Not authorized.", list.Text);
    }

    [Fact]
    public async Task Cross_tenant_engagement_is_not_found()
    {
        var tenantA = NewTenant();
        var engagementId = await SeedEngagementAsync(tenantA, "Private Engagement");
        using var client = await McpClientAsync(
            NewTenant(), new HashSet<Capability> { Capability.ReadEvidence });

        var detail = await CallToolAsync(
            client, "trex.get_engagement", new { engagementId = engagementId.ToString("D") });

        Assert.True(detail.IsError);
        Assert.Equal("Engagement not found.", detail.Text);
    }

    [Fact]
    public async Task Engagement_context_is_tenant_scoped_and_never_exposes_roe_secrets()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Context Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var context = await CallToolAsync(
            client, "trex.get_engagement_context", new { engagementId = engagementId.ToString("D") });

        Assert.False(context.IsError);
        Assert.Contains("hasApprovedRoe", context.Text);
        Assert.Contains("permittedActionClasses", context.Text);
        Assert.Contains("scopeRulesCount", context.Text);
        Assert.DoesNotContain("DocumentHash", context.Text);
        Assert.DoesNotContain("SignatureMetadata", context.Text);

        using var other = await McpClientAsync(
            NewTenant(), new HashSet<Capability> { Capability.ReadEvidence });
        var crossTenant = await CallToolAsync(
            other, "trex.get_engagement_context", new { engagementId = engagementId.ToString("D") });
        Assert.True(crossTenant.IsError);
        Assert.Equal("Engagement not found.", crossTenant.Text);
    }

    [Fact]
    public async Task List_tools_and_traffic_are_empty_for_a_new_engagement()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Empty Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var tools = await CallToolAsync(
            client, "trex.list_tools", new { engagementId = engagementId.ToString("D") });
        Assert.False(tools.IsError);
        Assert.Equal("[]", tools.Text);

        var traffic = await CallToolAsync(
            client, "trex.list_traffic", new { engagementId = engagementId.ToString("D") });
        Assert.False(traffic.IsError);
        Assert.Contains("\"total\":0", traffic.Text);

        var invalidPage = await CallToolAsync(
            client,
            "trex.list_traffic",
            new { engagementId = engagementId.ToString("D"), pageSize = 51 });
        Assert.True(invalidPage.IsError);
    }

    [Fact]
    public async Task New_read_tools_require_read_evidence()
    {
        var tenant = NewTenant();
        var engagementId = await SeedEngagementAsync(tenant, "Guarded Engagement");
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.RunEngagement });

        foreach (var tool in new[] { "trex.get_engagement_context", "trex.list_tools", "trex.list_traffic" })
        {
            var result = await CallToolAsync(
                client, tool, new { engagementId = engagementId.ToString("D") });
            Assert.True(result.IsError);
            Assert.Equal("Not authorized.", result.Text);
        }
    }

    [Fact]
    public async Task Unknown_schema_field_is_rejected()
    {
        var tenant = NewTenant();
        using var client = await McpClientAsync(
            tenant, new HashSet<Capability> { Capability.ReadEvidence });

        var result = await CallToolAsync(
            client, "trex.list_engagements", new { state = "Draft", bogus = 1 });

        Assert.True(result.IsError);
        Assert.Contains("bogus", result.Text);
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
                "mcp-read-test",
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
        var root = document.RootElement;
        Assert.False(root.TryGetProperty("error", out _));
        var result = root.GetProperty("result");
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